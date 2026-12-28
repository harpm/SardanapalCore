using AutoMapper;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.StateMachine;
using Sardanapal.Ef.Repository;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.Service;
using Sardanapal.ViewModel.Response;
using Xunit;

namespace Sardanapal.Ef.Tests.Integration
{
    public class StateMachineTransactionTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StatableServicesUseStateMachineForOrdinaryCreateAndEdit(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            IStatableCrudService<int, Invoice, InvoiceState, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel> service =
                CreateService(context, panel);
            ICrudService<int, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel> crud = service;

            InitialStateSelectionRequiredException<InvoiceState> missing =
                await Assert.ThrowsAsync<InitialStateSelectionRequiredException<InvoiceState>>(() => crud.Add(new() { LineCount = 2 }));
            Assert.Equal([InvoiceState.Draft, InvoiceState.ImportedDraft], missing.AvailableStates);
            Assert.Equal(1, await context.Invoices.CountAsync());

            IResponse<int> sole = await crud.Add(new() { LineCount = 1, State = InvoiceState.Finalized });
            Assert.True(sole.IsSuccess);
            Assert.Equal(InvoiceState.Draft, (await context.Invoices.FindAsync(sole.Data))!.State);

            IResponse<int> selected = await service.Add(new() { LineCount = 2 }, InvoiceState.ImportedDraft, default);
            Assert.True(selected.IsSuccess);
            Invoice invoice = (await context.Invoices.FindAsync(selected.Data))!;
            Assert.Equal(InvoiceState.ImportedDraft, invoice.State);

            IResponse<int> rejected = await service.Add(new() { LineCount = 1 }, InvoiceState.ImportedDraft, default);
            Assert.Equal(StatusCode.Failed, rejected.StatusCode);
            Assert.Equal(3, await context.Invoices.CountAsync());

            Assert.True((await crud.Edit(invoice.Id, new() { LineCount = 3, State = InvoiceState.ImportedDraft })).IsSuccess);
            Assert.Equal(InvoiceState.ImportedDraft, invoice.State);
            Assert.Equal(3, invoice.LineCount);

            IResponse<bool> illegalEdit = await crud.Edit(invoice.Id, new() { LineCount = 9, State = InvoiceState.Finalized });
            Assert.Equal(StatusCode.Forbidden, illegalEdit.StatusCode);
            Assert.Contains("ChangeState", illegalEdit.UserMessage);
            Assert.Equal(InvoiceState.ImportedDraft, invoice.State);

            // A failed operation is not followed by another write on the same context.
            await using InvoiceContext verification = new(options);
            Invoice persisted = (await verification.Invoices.FindAsync(invoice.Id))!;
            Assert.Equal(InvoiceState.ImportedDraft, persisted.State);
            Assert.Equal(3, persisted.LineCount);

            persisted.ApplyState(InvoiceState.Finalized);
            await verification.SaveChangesAsync();
            var finalizedService = CreateService(verification, panel);
            Assert.Equal(StatusCode.Forbidden, (await finalizedService.Edit(persisted.Id, new() { LineCount = 9, State = InvoiceState.Draft })).StatusCode);
            Assert.Equal(3, persisted.LineCount);
            Assert.Equal(InvoiceState.Finalized, persisted.State);
        }

        [Fact]
        public async Task PlainEfCrudCannotBypassStateMachineForStatableEntity()
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            Invoice invoice = await context.Invoices.SingleAsync();
            IMapper mapper = new MapperConfiguration(cfg => cfg.CreateMap<InvoiceModel, Invoice>()).CreateMapper();
            PlainInvoiceService service = new(new(context), new(context), mapper);
            Assert.Equal(StatusCode.Forbidden, (await service.Edit(invoice.Id, new() { State = InvoiceState.Finalized })).StatusCode);
            Assert.False((await service.CanDelete(invoice.Id)).Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(invoice.Id)).StatusCode);
            Assert.Equal(InvoiceState.Draft, invoice.State);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RejectedEditMapsOnceAndDoesNotSave(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            Invoice invoice = await context.Invoices.SingleAsync();
            invoice.SetLineCount(2); // pending edit, different from database snapshot
            int calls = 0;
            IMapper mapper = new MapperConfiguration(cfg => cfg.CreateMap<InvoiceModel, Invoice>()
                .ForMember(x => x.State, opt => opt.Ignore())
                .AfterMap((model, entity) =>
                {
                    calls++;
                    if (entity.Version > 2) entity.ApplyState(InvoiceState.Finalized);
                })).CreateMapper();
            var service = CreateService(context, panel, mapperOverride: mapper);

            Assert.Equal(StatusCode.Forbidden, (await service.Edit(invoice.Id, new() { LineCount = 9 })).StatusCode);
            Assert.Equal(1, calls);
            Assert.Equal(InvoiceState.Draft, invoice.State);
            await using InvoiceContext verification = new(options);
            Invoice persisted = await verification.Invoices.SingleAsync();
            Assert.Equal(1, persisted.LineCount);
            var missingService = CreateService(verification, panel, mapperOverride: mapper);
            Assert.Equal(StatusCode.NotExists, (await missingService.Edit(404, new() { LineCount = 9 })).StatusCode);
            Assert.Equal(1, calls);
            Assert.Equal(InvoiceState.Draft, persisted.State);
        }

        [Fact]
        public async Task CallerSerializableTransactionProtectsDeleteAgainstConcurrentWrite()
        {
            string connectionString = $"Data Source=guard-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Default Timeout=1";
            await using SqliteConnection connection = new(connectionString);
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext deletingContext = new(options);
            int id = (await deletingContext.Invoices.SingleAsync()).Id;
            await using SqliteConnection competingConnection = new(connectionString);
            await competingConnection.OpenAsync();
            await using IDbContextTransaction transaction = await deletingContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            bool writeBlocked = false;
            var service = CreateService(deletingContext, panel: false, deleteObserver: () =>
            {
                using SqliteCommand command = competingConnection.CreateCommand();
                command.CommandText = "UPDATE Invoices SET State = $state WHERE Id = $id";
                command.Parameters.AddWithValue("$state", (int)InvoiceState.Finalized);
                command.Parameters.AddWithValue("$id", id);
                command.CommandTimeout = 1;
                SqliteException blocked = Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
                Assert.Contains(blocked.SqliteErrorCode, new[] { 5, 6 }); // SQLITE_BUSY / SQLITE_LOCKED
                writeBlocked = true;
            });

            Assert.True((await service.Delete(id)).IsSuccess);
            Assert.True(writeBlocked);
            Assert.Same(transaction, deletingContext.Database.CurrentTransaction);
            await transaction.CommitAsync();
            await using InvoiceContext verification = new(options);
            Assert.Empty(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DeleteReadsPersistedStateWithoutOpeningTransaction(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext deletingContext = new(options);
            Invoice staleDraft = await deletingContext.Invoices.SingleAsync();
            await using (InvoiceContext changingContext = new(options))
            {
                var changingService = CreateService(changingContext, panel);
                Assert.True((await changingService.ChangeState(staleDraft.Id, InvoiceState.Finalized)).IsSuccess);
            }

            bool policyChecked = false;
            var deletingService = CreateService(deletingContext, panel, deleteObserver: () =>
            {
                Assert.Null(deletingContext.Database.CurrentTransaction);
                policyChecked = true;
            });
            Assert.Equal(InvoiceState.Draft, staleDraft.State);
            Assert.Equal(StatusCode.Forbidden, (await deletingService.Delete(staleDraft.Id)).StatusCode);
            Assert.True(policyChecked);
            await using InvoiceContext verification = new(options);
            Assert.Equal(InvoiceState.Finalized, (await verification.Invoices.FindAsync(staleDraft.Id))!.State);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DeleteSucceedsWithoutExplicitTransaction(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            int id = (await context.Invoices.SingleAsync()).Id;
            bool policyChecked = false;
            var service = CreateService(context, panel, deleteObserver: () =>
            {
                Assert.Null(context.Database.CurrentTransaction);
                policyChecked = true;
            });

            Assert.True((await service.Delete(id)).IsSuccess);
            Assert.True(policyChecked);
            Assert.Null(context.Database.CurrentTransaction);

            await using InvoiceContext verification = new(options);
            Assert.Empty(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DeleteReusesSerializableCallerTransactionWithoutCommittingIt(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                int id = (await context.Invoices.SingleAsync()).Id;
                var service = CreateService(context, panel);
                Assert.True((await service.Delete(id)).IsSuccess);
                Assert.Same(transaction, context.Database.CurrentTransaction);
                Assert.Empty(await context.Invoices.ToListAsync());
                await transaction.RollbackAsync();
            }

            await using InvoiceContext verification = new(options);
            Assert.Single(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DeleteAcceptsCallerSelectedIsolationWithoutCommitting(bool panel)
        {
            await using SqliteConnection connection = new($"Data Source=weak-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadUncommitted);
                Assert.Equal(System.Data.IsolationLevel.ReadUncommitted, transaction.GetDbTransaction().IsolationLevel);
                int id = (await context.Invoices.SingleAsync()).Id;
                bool policyCalled = false;
                var service = CreateService(context, panel, deleteObserver: () => policyCalled = true);
                Assert.True((await service.Delete(id)).IsSuccess);
                Assert.True(policyCalled);
                Assert.Same(transaction, context.Database.CurrentTransaction);
                await transaction.RollbackAsync();
            }

            await using InvoiceContext verification = new(options);
            Assert.Single(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DeleteReportsSaveFailureWithoutOpeningExplicitTransaction(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE TRIGGER reject_delete BEFORE DELETE ON Invoices BEGIN SELECT RAISE(ABORT, 'Deletion rejected'); END");
                int id = (await context.Invoices.SingleAsync()).Id;
                bool policyCalled = false;
                IDbContextTransaction? observedTransaction = null;
                var service = CreateService(context, panel, deleteObserver: () =>
                {
                    policyCalled = true;
                    observedTransaction = context.Database.CurrentTransaction;
                });
                Assert.Equal(StatusCode.Exception, (await service.Delete(id)).StatusCode);
                Assert.True(policyCalled);
                Assert.Null(observedTransaction);
                Assert.Null(context.Database.CurrentTransaction);
            }

            await using InvoiceContext verification = new(options);
            Assert.Single(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StatableServicesAllowDeletionWhenHandlerDoesNotOverridePolicy(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            int id = (await context.Invoices.SingleAsync()).Id;
            IMapper mapper = new MapperConfiguration(cfg => cfg.CreateMap<InvoiceModel, Invoice>()).CreateMapper();
            EFDatabaseManager<InvoiceContext> manager = new(context);
            InvoiceRepository repository = new(context);
            IStateMachineHandler<Invoice, InvoiceState> handler = new DefaultDeleteInvoiceHandler();
            IStatableCrudService<int, Invoice, InvoiceState, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel> service =
                panel ? new InvoicePanelService(manager, repository, mapper, handler)
                    : new InvoiceCrudService(manager, repository, mapper, handler);

            IResponse<bool> permission = await service.CanDelete(id);
            Assert.True(permission.IsSuccess);
            Assert.True(permission.Data);
            Assert.Null(context.Database.CurrentTransaction);
            Assert.True((await service.Delete(id)).IsSuccess);
            Assert.Null(context.Database.CurrentTransaction);

            await using InvoiceContext verification = new(options);
            Assert.Empty(await verification.Invoices.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChangeStateAndDeleteRespectHandlerPolicies(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            var service = CreateService(context, panel);
            int id = (await context.Invoices.SingleAsync()).Id;
            Assert.Equal(StatusCode.NotExists, (await service.ChangeState(404, InvoiceState.Finalized)).StatusCode);
            Assert.Equal(StatusCode.Forbidden, (await service.ChangeState(id, InvoiceState.ImportedDraft)).StatusCode);
            Assert.True((await service.CanDelete(id)).Data);
            Invoice invoice = (await context.Invoices.FindAsync(id))!;
            invoice.SetLineCount(0);
            await context.SaveChangesAsync();
            Assert.Equal(StatusCode.Forbidden, (await service.ChangeState(id, InvoiceState.Finalized)).StatusCode);
            Assert.Equal(InvoiceState.Draft, invoice.State);
            invoice.SetLineCount(1);
            await context.SaveChangesAsync();
            Assert.True((await service.ChangeState(id, InvoiceState.Finalized)).IsSuccess);
            Assert.False((await service.CanDelete(id)).Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(id)).StatusCode);
            Assert.Equal(StatusCode.NotExists, (await service.Delete(404)).StatusCode);
            int draftId = (await service.Add(new() { LineCount = 1 })).Data;
            Assert.True((await service.Delete(draftId)).IsSuccess);

            await using InvoiceContext verification = new(options);
            Invoice remaining = await verification.Invoices.SingleAsync();
            Assert.Equal(id, remaining.Id);
            Assert.Equal(InvoiceState.Finalized, remaining.State);
            Assert.Single(await verification.History.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChangeStateRollsBackWhenTheHookFails(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                var service = CreateService(context, panel, failSubscriber: true);
                int id = (await context.Invoices.SingleAsync()).Id;
                Assert.Equal(StatusCode.Exception, (await service.ChangeState(id, InvoiceState.Finalized)).StatusCode);
            }

            await using InvoiceContext verification = new(options);
            Assert.Equal(InvoiceState.Draft, (await verification.Invoices.SingleAsync()).State);
            Assert.Empty(await verification.History.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChangeStatePersistsEvenWhenContextDefaultsToNoTracking(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            int id;
            await using (InvoiceContext context = new(options))
            {
                context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
                id = (await context.Invoices.SingleAsync()).Id;
                var service = CreateService(context, panel);
                Assert.True((await service.ChangeState(id, InvoiceState.Finalized)).IsSuccess);
            }
            await using InvoiceContext verification = new(options);
            Assert.Equal(InvoiceState.Finalized, (await verification.Invoices.FindAsync(id))!.State);
            Assert.Single(await verification.History.ToListAsync());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task FailedTransitionRollsBackDatabaseAccordingToTransactionOwnership(bool panel, bool ambient)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext context = new(options);
            Invoice invoice = await context.Invoices.SingleAsync();
            await using IDbContextTransaction? transaction = ambient ? await context.Database.BeginTransactionAsync() : null;
            Invoice unrelated = new();
            unrelated.ApplyState(InvoiceState.Draft);
            unrelated.SetLineCount(4);
            context.Add(unrelated);
            var service = CreateService(context, panel, failSubscriber: true);

            Assert.Equal(StatusCode.Exception, (await service.ChangeState(invoice.Id, InvoiceState.Finalized)).StatusCode);
            // The service does not commit or roll back the caller's transaction.
            Assert.Same(transaction, context.Database.CurrentTransaction);
            if (transaction is not null)
            {
                await transaction.RollbackAsync();
            }

            // Do not save or reuse the failed context; the caller owns tracker recovery.
            await using InvoiceContext verification = new(options);
            Assert.Single(await verification.Invoices.ToListAsync());
            Assert.All(await verification.Invoices.ToListAsync(), item => Assert.Equal(InvoiceState.Draft, item.State));
            Assert.Empty(await verification.History.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChangeStateUsesCallersTransaction(bool panel)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
                var service = CreateService(context, panel);
                int id = (await context.Invoices.SingleAsync()).Id;
                Assert.True((await service.ChangeState(id, InvoiceState.Finalized)).IsSuccess);
                Assert.Same(transaction, context.Database.CurrentTransaction);
                await transaction.RollbackAsync();
            }

            await using InvoiceContext verification = new(options);
            Assert.Equal(InvoiceState.Draft, (await verification.Invoices.SingleAsync()).State);
            Assert.Empty(await verification.History.ToListAsync());
        }

        [Fact]
        public async Task StatableCreateUsesTheCallersExistingTransaction()
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
                var service = CreateService(context, panel: false);
                Assert.True((await service.Add(new() { LineCount = 2 }, InvoiceState.ImportedDraft, default)).IsSuccess);
                Assert.Equal(2, await context.Invoices.CountAsync());
                await transaction.RollbackAsync();
            }

            await using InvoiceContext verification = new(options);
            Assert.Equal(1, await verification.Invoices.CountAsync());
        }

        [Fact]
        public async Task StatableCreateRollsBackWhenAnAfterTransitionSubscriberFails()
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using (InvoiceContext context = new(options))
            {
                var service = CreateService(context, panel: false, failSubscriber: true);
                IResponse<int> response = await service.Add(new() { LineCount = 1 });
                Assert.Equal(StatusCode.Exception, response.StatusCode);
            }

            await using InvoiceContext verification = new(options);
            Assert.Equal(1, await verification.Invoices.CountAsync());
            Assert.Empty(await verification.History.ToListAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CallerCommitsOrRollsBackStateAndHookWritesTogether(bool failAfterWrite)
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);

            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
                Invoice invoice = await context.Invoices.SingleAsync();
                InvoiceHandler handler = new(context, failAfterWrite);

                if (failAfterWrite)
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                        await handler.TransitionAsync(invoice, InvoiceState.Finalized));
                    await transaction.RollbackAsync();
                }
                else
                {
                    Assert.Equal(TransitionStatus.Applied, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
                    await context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
            }

            await using InvoiceContext verification = new(options);
            Invoice persisted = await verification.Invoices.SingleAsync();
            Assert.Equal(failAfterWrite ? InvoiceState.Draft : InvoiceState.Finalized, persisted.State);
            Assert.Equal(failAfterWrite ? 0 : 1, await verification.History.CountAsync());
        }

        [Fact]
        public async Task StaleDraftEditCannotOverwriteACommittedFinalization()
        {
            await using SqliteConnection connection = new("Data Source=:memory:");
            await connection.OpenAsync();
            DbContextOptions<InvoiceContext> options = await CreateDatabaseAsync(connection);
            await using InvoiceContext editor = new(options);
            Invoice staleDraft = await editor.Invoices.SingleAsync();

            await using (InvoiceContext context = new(options))
            {
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
                Invoice invoice = await context.Invoices.SingleAsync();
                InvoiceHandler handler = new(context, failAfterWrite: false);
                Assert.Equal(TransitionStatus.Applied, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            staleDraft.SetLineCount(2);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await editor.SaveChangesAsync());

            await using InvoiceContext verification = new(options);
            Invoice persisted = await verification.Invoices.SingleAsync();
            Assert.Equal(InvoiceState.Finalized, persisted.State);
            Assert.Equal(1, persisted.LineCount);
        }

        private static async Task<DbContextOptions<InvoiceContext>> CreateDatabaseAsync(SqliteConnection connection)
        {
            DbContextOptions<InvoiceContext> options = new DbContextOptionsBuilder<InvoiceContext>()
                .UseSqlite(connection)
                .Options;
            await using InvoiceContext context = new(options);
            await context.Database.EnsureCreatedAsync();
            Invoice invoice = new();
            invoice.ApplyState(InvoiceState.Draft);
            invoice.SetLineCount(1);
            context.Invoices.Add(invoice);
            await context.SaveChangesAsync();
            return options;
        }

        private static IStatableCrudService<int, Invoice, InvoiceState, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel>
            CreateService(InvoiceContext context, bool panel, bool failSubscriber = false, IMapper? mapperOverride = null, Action? deleteObserver = null)
        {
            IMapper mapper = mapperOverride ?? new MapperConfiguration(cfg => cfg.CreateMap<InvoiceModel, Invoice>()).CreateMapper();
            EFDatabaseManager<InvoiceContext> manager = new(context);
            InvoiceRepository repository = new(context);
            IStateMachineHandler<Invoice, InvoiceState> handler = new InvoiceHandler(context, failAfterWrite: false, deleteObserver);
            if (failSubscriber)
            {
                handler.AfterTransition += async (transition, ct) =>
                {
                    context.History.Add(new() { InvoiceId = transition.Entity.Id });
                    await context.SaveChangesAsync(ct);
                    throw new InvalidOperationException("Subscriber failed after writing.");
                };
            }

            return panel ? new InvoicePanelService(manager, repository, mapper, handler) : new InvoiceCrudService(manager, repository, mapper, handler);
        }

        private enum InvoiceState
        {
            Draft,
            ImportedDraft,
            Finalized
        }

        private sealed class Invoice : IBaseEntityModel<int>, IStatableEntity<InvoiceState>
        {
            public int Id { get; set; }
            public InvoiceState? State { get; private set; }
            public int Version { get; private set; }
            public int LineCount { get; private set; }

            InvoiceState? IStatableEntity<InvoiceState>.State
            {
                get => State;
                set => State = value;
            }

            public void ApplyState(InvoiceState state)
            {
                State = state;
                Version++;
            }

            public void SetLineCount(int count)
            {
                if (State == InvoiceState.Finalized)
                {
                    throw new InvalidOperationException("A finalized invoice cannot be edited.");
                }

                LineCount = count;
                Version++;
            }
        }

        private sealed class InvoiceHistory
        {
            public int Id { get; set; }
            public int InvoiceId { get; set; }
        }

        private sealed class InvoiceContext(DbContextOptions<InvoiceContext> options) : DbContext(options), ISdUnitOfWork
        {
            public DbSet<Invoice> Invoices => Set<Invoice>();
            public DbSet<InvoiceHistory> History => Set<InvoiceHistory>();

            public Type[] GetDomainModels()
            {
                return [typeof(Invoice)];
            }

            public void ApplyFluentConfigs<T>(EntityTypeBuilder<T> entity) where T : class, IDomainModel
            {
            }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Invoice>().Property(invoice => invoice.Version).IsConcurrencyToken();
            }
        }

        private sealed class DefaultDeleteInvoiceHandler()
            : StateMachineHandlerBase<Invoice, InvoiceState>([])
        {
            protected override InvoiceState? GetState(Invoice entity)
            {
                return entity.State;
            }

            protected override IEnumerable<InitialState<Invoice, InvoiceState>> GetInitialStates(Invoice entity)
            {
                return [new(InvoiceState.Draft)];
            }

            protected override void SetState(Invoice entity, InvoiceState state)
            {
                entity.ApplyState(state);
            }
        }

        private sealed class InvoiceHandler(InvoiceContext context, bool failAfterWrite, Action? deleteObserver = null)
            : StateMachineHandlerBase<Invoice, InvoiceState>([new(InvoiceState.Draft, InvoiceState.Finalized, (invoice, _) => ValueTask.FromResult(invoice.LineCount > 0))])
        {
            protected override InvoiceState? GetState(Invoice entity)
            {
                return entity.State;
            }

            protected override IEnumerable<InitialState<Invoice, InvoiceState>> GetInitialStates(Invoice entity)
            {
                return [new(InvoiceState.Draft), new(InvoiceState.ImportedDraft, (invoice, _) => ValueTask.FromResult(invoice.LineCount > 1))];
            }

            public override ValueTask<bool> CanEditAsync(Invoice entity, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult(entity.State is InvoiceState.Draft or InvoiceState.ImportedDraft);
            }

            public override ValueTask<bool> CanDeleteAsync(Invoice entity, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                deleteObserver?.Invoke();
                return ValueTask.FromResult(entity.State == InvoiceState.Draft);
            }

            protected override void SetState(Invoice entity, InvoiceState state)
            {
                entity.ApplyState(state);
            }

            protected override async ValueTask AfterTransitionAsync(TransitionContext<Invoice, InvoiceState> transition, CancellationToken cancellationToken)
            {
                if (transition.From is null)
                {
                    Assert.NotNull(context.Database.CurrentTransaction);
                }
                else
                {
                    context.History.Add(new() { InvoiceId = transition.Entity.Id });
                    if (failAfterWrite)
                    {
                        await context.SaveChangesAsync(cancellationToken);
                        throw new InvalidOperationException("Hook failed after writing.");
                    }
                }

                await base.AfterTransitionAsync(transition, cancellationToken);
            }
        }

        private sealed class InvoiceModel
        {
            public int LineCount { get; set; }
            public InvoiceState? State { get; set; }
        }

        private sealed class InvoiceRepository(InvoiceContext context) : EFRepositoryBase<InvoiceContext, int, Invoice>(context);

        private sealed class PlainInvoiceService(EFDatabaseManager<InvoiceContext> manager, InvoiceRepository repository, IMapper mapper)
            : EFCrudServiceBase<EFDatabaseManager<InvoiceContext>, InvoiceRepository, int, Invoice, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel>(manager, repository, mapper, NullLogger.Instance)
        {
            protected override string ServiceName => "PlainInvoices";
            protected override IQueryable<Invoice> Search(IQueryable<Invoice> entities, InvoiceModel searchVM)
            {
                return entities;
            }
        }

        private sealed class InvoiceCrudService(EFDatabaseManager<InvoiceContext> manager, InvoiceRepository repository, IMapper mapper,
            IStateMachineHandler<Invoice, InvoiceState> handler)
            : EFStatableCrudServiceBase<EFDatabaseManager<InvoiceContext>, InvoiceRepository, int, Invoice, InvoiceState, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel>(
                manager, repository, mapper, NullLogger.Instance, handler)
        {
            protected override string ServiceName => "Invoices";

            protected override IQueryable<Invoice> Search(IQueryable<Invoice> entities, InvoiceModel searchVM)
            {
                return entities;
            }
        }

        private sealed class InvoicePanelService(EFDatabaseManager<InvoiceContext> manager, InvoiceRepository repository, IMapper mapper,
            IStateMachineHandler<Invoice, InvoiceState> handler)
            : EFStatablePanelServiceBase<EFDatabaseManager<InvoiceContext>, InvoiceRepository, int, Invoice, InvoiceState, InvoiceModel, InvoiceModel, InvoiceModel, InvoiceModel>(
                manager, repository, mapper, NullLogger.Instance, handler)
        {
            protected override string ServiceName => "Invoices";

            protected override IQueryable<Invoice> Search(IQueryable<Invoice> entities, InvoiceModel searchVM)
            {
                return entities;
            }
        }
    }
}

using System.Data.Common;
using System.Text.RegularExpressions;
using AutoMapper;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Sardanapal.Contract.IModel;
using Sardanapal.Domain.Model;
using Sardanapal.Ef.Repository;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.Service;
using Sardanapal.Share.Exceptions;
using Sardanapal.ViewModel.Response;
using Xunit;

namespace Sardanapal.Ef.Tests.Integration;

public class ConsistentEntityTests
{
    [Fact]
    public async Task AllConsistentModelsInitializeAndIncrementVersionOnlyOnWrite()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext context = CreateContext(connection);
        context.Database.EnsureCreated();

        AuditedItem audited = new() { Id = 1, Name = "Original" };
        LogicalAuditedItem logicalAudited = new() { Id = 1, Name = "Original" };
        IConsistentEntityModelBase[] entities =
        [
            new Item { Id = 1, Name = "Original", Version = 99 },
            audited,
            new LogicalItem { Id = 1, Name = "Original" },
            logicalAudited,
            new CustomItem { Id = 1, Name = "Original" }
        ];
        context.AddRange(entities);
        Assert.Equal(entities.Length, await context.SaveChangesAsync());
        Assert.All(entities, entity => Assert.Equal(1L, entity.Version));
        Assert.Equal(42, audited.CreateBy);
        Assert.Equal(42, logicalAudited.CreateBy);

        Assert.Equal(0, context.SaveChanges());
        Assert.All(entities, entity => Assert.Equal(1L, entity.Version));

        foreach (IConsistentEntityModelBase entity in entities)
        {
            Assert.True(context.Entry(entity).Metadata.FindProperty(nameof(entity.Version))!.IsConcurrencyToken);
            context.Entry(entity).Property("Name").CurrentValue = "Updated";
            entity.Version = 99;
        }
        Assert.Equal(entities.Length, context.SaveChanges());
        Assert.All(entities, entity => Assert.Equal(2L, entity.Version));
        Assert.Equal(42, audited.ModifiedBy);
        Assert.Equal(42, logicalAudited.ModifiedBy);

        using TestContext verification = CreateContext(connection);
        Assert.Equal(2L, (await verification.Set<Item>().SingleAsync()).Version);
        Assert.Equal(2L, (await verification.Set<AuditedItem>().SingleAsync()).Version);
        Assert.Equal(2L, (await verification.Set<LogicalItem>().SingleAsync()).Version);
        Assert.Equal(2L, (await verification.Set<LogicalAuditedItem>().SingleAsync()).Version);
        Assert.Equal(2L, (await verification.Set<CustomItem>().SingleAsync()).Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleUpdateThrowsConflictUsingOriginalVersion(bool asyncSave)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        first.Add(new Item { Id = 1, Name = "Original" });
        first.SaveChanges();
        using TestContext second = CreateContext(connection);
        Item current = await first.Set<Item>().SingleAsync();
        Item stale = await second.Set<Item>().SingleAsync();

        current.Name = "Winner";
        await first.SaveChangesAsync();
        stale.Name = "Loser";
        // Even a changed current version cannot replace the original tracked version.
        stale.Version = current.Version;
        IEFDatabaseManager manager = new EFDatabaseManager<TestContext>(second);

        SdDataConflictException exception;
        if (asyncSave)
        {
            exception = await Assert.ThrowsAsync<SdDataConflictException>(() => manager.SaveChangesAsync());
        }
        else
        {
            exception = Assert.Throws<SdDataConflictException>(() => manager.SaveChanges());
        }
        Assert.IsType<DbUpdateConcurrencyException>(exception.InnerException);
        Assert.Equal(1L, second.Entry(stale).OriginalValues.GetValue<long>(nameof(stale.Version)));

        IResponse<bool> response = new Response<bool>(NullLogger.Instance);
        await response.FillAsync(async () => await manager.SaveChangesAsync());
        Assert.False(response.IsSuccess);
        Assert.Equal(StatusCode.Conflict, response.StatusCode);

        using TestContext verification = CreateContext(connection);
        Item persisted = await verification.Set<Item>().SingleAsync();
        Assert.Equal("Winner", persisted.Name);
        Assert.Equal(2L, persisted.Version);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StaleHardDeleteCannotDeleteUpdatedEntity(bool range, bool asyncDelete)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        first.AddRange(new Item { Id = 1, Name = "Original" }, new Item { Id = 2, Name = "Other" });
        first.SaveChanges();
        using TestContext second = CreateContext(connection);
        TestRepository<Item> repository = new(second);
        await repository.FetchByIdAsync(1);
        Item current = await first.Set<Item>().SingleAsync(item => item.Id == 1);
        current.Name = "Updated";
        await first.SaveChangesAsync();

        if (range && asyncDelete)
        {
            await repository.DeleteRangeAsync([1, 2]);
        }
        else if (range)
        {
            repository.DeleteRange([1, 2]);
        }
        else if (asyncDelete)
        {
            await repository.DeleteAsync(1);
        }
        else
        {
            repository.Delete(1);
        }
        Assert.Equal(2, await first.Set<Item>().CountAsync());
        await Assert.ThrowsAsync<SdDataConflictException>(() => second.SaveChangesAsync());

        using TestContext verification = CreateContext(connection);
        Assert.Equal(2, await verification.Set<Item>().CountAsync());
        Item persisted = await verification.Set<Item>().SingleAsync(item => item.Id == 1);
        Assert.Equal("Updated", persisted.Name);
        Assert.Equal(2L, persisted.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleSoftDeleteCannotDeleteUpdatedEntity(bool range)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        LogicalItem current = new() { Id = 1, Name = "Original" };
        first.Add(current);
        first.SaveChanges();
        using TestContext second = CreateContext(connection);
        TestRepository<LogicalItem> repository = new(second);
        await repository.FetchByIdAsync(1);
        current.Name = "Updated";
        await first.SaveChangesAsync();

        if (range)
        {
            await repository.DeleteRangeAsync([1]);
        }
        else
        {
            await repository.DeleteAsync(1);
        }
        await Assert.ThrowsAsync<SdDataConflictException>(() => second.SaveChangesAsync());

        using TestContext verification = CreateContext(connection);
        LogicalItem persisted = await verification.Set<LogicalItem>().SingleAsync();
        Assert.False(persisted.IsDeleted);
        Assert.Equal(2L, persisted.Version);
        Assert.Equal("Updated", persisted.Name);
    }

    [Fact]
    public async Task SuccessfulRangeDeletesWaitForCallerSaveAndSoftDeleteAdvancesVersion()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext context = CreateContext(connection);
        context.Database.EnsureCreated();
        context.AddRange(new Item { Id = 1, Name = "Hard" }, new LogicalItem { Id = 1, Name = "Soft" });
        await context.SaveChangesAsync();

        TestRepository<Item> items = new(context);
        TestRepository<LogicalItem> logicalItems = new(context);
        items.DeleteRange([1]);
        await logicalItems.DeleteRangeAsync([1]);

        using TestContext verification = CreateContext(connection);
        Assert.Equal(1, await verification.Set<Item>().CountAsync());
        Assert.Equal(1, await verification.Set<LogicalItem>().CountAsync());
        await context.SaveChangesAsync();
        Assert.Empty(await verification.Set<Item>().ToListAsync());
        Assert.Empty(await verification.Set<LogicalItem>().ToListAsync());
        LogicalItem deleted = await verification.Set<LogicalItem>().IgnoreQueryFilters().SingleAsync();
        Assert.True(deleted.IsDeleted);
        Assert.Equal(2L, deleted.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StagedDeletionFailsIfAnotherOperationDeletesTheRowBeforeSave(bool range)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        Item item = new() { Id = 1, Name = "Original" };
        first.Add(item);
        await first.SaveChangesAsync();
        using TestContext second = CreateContext(connection);
        TestRepository<Item> repository = new(second);
        Item stale = await repository.FetchByIdAsync(1);

        if (range)
        {
            await repository.DeleteRangeAsync([1]);
        }
        else
        {
            await repository.DeleteAsync(1);
        }
        Assert.Equal(EntityState.Deleted, second.Entry(stale).State);
        first.Remove(item);
        await first.SaveChangesAsync();
        SdDataConflictException conflict = await Assert.ThrowsAsync<SdDataConflictException>(() => second.SaveChangesAsync());
        Assert.IsType<DbUpdateConcurrencyException>(conflict.InnerException);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.DeleteAsync(99));
    }

    [Fact]
    public async Task DeletionQueryUsesExistingMissingRowBehavior()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext writer = CreateContext(connection);
        writer.Database.EnsureCreated();
        Item item = new() { Id = 1, Name = "Original" };
        writer.Add(item);
        await writer.SaveChangesAsync();
        using TestContext deletingContext = CreateContext(connection);
        TestRepository<Item> repository = new(deletingContext);
        Item tracked = await repository.FetchByIdAsync(1);
        writer.Remove(item);
        await writer.SaveChangesAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.DeleteAsync(1));
        await repository.DeleteRangeAsync([1]);
        Assert.Equal(EntityState.Unchanged, deletingContext.Entry(tracked).State);
        Assert.Equal(0, await deletingContext.SaveChangesAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TrackedDeletionUsesOriginalVersionInAtomicSql(bool logical, bool range)
    {
        const int id = 17;
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        Item hard = new() { Id = id, Name = "Original" };
        LogicalItem soft = new() { Id = id, Name = "Original" };
        first.AddRange(hard, soft);
        await first.SaveChangesAsync();

        CommandRecorder recorder = new();
        using TestContext second = CreateContext(connection, recorder);
        TestRepository<Item> hardRepository = new(second);
        TestRepository<LogicalItem> softRepository = new(second);
        if (logical)
        {
            await softRepository.FetchByIdAsync(id);
            soft.Name = "Updated";
        }
        else
        {
            await hardRepository.FetchByIdAsync(id);
            hard.Name = "Updated";
        }
        await first.SaveChangesAsync();
        recorder.Commands.Clear();

        if (logical && range)
        {
            await softRepository.DeleteRangeAsync([id]);
        }
        else if (logical)
        {
            await softRepository.DeleteAsync(id);
        }
        else if (range)
        {
            hardRepository.DeleteRange([id]);
        }
        else
        {
            hardRepository.Delete(id);
        }
        Assert.StartsWith("SELECT ", Assert.Single(recorder.Commands).Sql.TrimStart());
        recorder.Commands.Clear();

        SdDataConflictException conflict = await Assert.ThrowsAsync<SdDataConflictException>(() => second.SaveChangesAsync());
        Assert.IsType<DbUpdateConcurrencyException>(conflict.InnerException);
        RecordedCommand command = Assert.Single(recorder.Commands);
        Assert.StartsWith(logical ? "UPDATE " : "DELETE FROM ", command.Sql.TrimStart());
        Match keyMatch = Regex.Match(command.Sql, @"WHERE\s+""Id""\s*=\s*(?<parameter>@\w+)");
        Match versionMatch = Regex.Match(command.Sql, @"AND\s+""Version""\s*=\s*(?<parameter>@\w+)");
        Assert.True(keyMatch.Success, command.Sql);
        Assert.True(versionMatch.Success, command.Sql);
        Assert.Equal((long)id, Convert.ToInt64(command.Parameters[keyMatch.Groups["parameter"].Value]));
        Assert.Equal(1L, Convert.ToInt64(command.Parameters[versionMatch.Groups["parameter"].Value]));
    }

    [Fact]
    public async Task ConcurrentUpdateAfterDeletePermissionCheckReturnsConflictWhenEntityIsAlreadyTracked()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext writer = CreateContext(connection);
        writer.Database.EnsureCreated();
        Item item = new() { Id = 1, Name = "Original" };
        writer.Add(item);
        await writer.SaveChangesAsync();
        using TestContext deletingContext = CreateContext(connection);
        deletingContext.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        TestRepository<Item> repository = new(deletingContext);
        // The permission query is non-tracking; retain a tracked snapshot explicitly.
        await repository.FetchAll().AsTracking().SingleAsync(entity => entity.Id == 1);
        int checks = 0;
        DeleteValidationService service = new(new EFDatabaseManager<TestContext>(deletingContext), repository, async ct =>
        {
            checks++;
            item.Name = "Changed after permission check";
            await writer.SaveChangesAsync(ct);
        });

        IResponse<bool> response = await service.Delete(1);

        Assert.Equal(StatusCode.Conflict, response.StatusCode);
        Assert.False(response.IsSuccess);
        Assert.Equal(1, checks);
        using TestContext verification = CreateContext(connection);
        Item persisted = await verification.Set<Item>().SingleAsync();
        Assert.Equal("Changed after permission check", persisted.Name);
        Assert.Equal(2L, persisted.Version);
    }

    [Fact]
    public async Task NonConsistentModelsKeepExistingBehavior()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using TestContext first = CreateContext(connection);
        first.Database.EnsureCreated();
        OrdinaryItem item = new() { Id = 1, Name = "Original", Version = 99 };
        first.Add(item);
        first.SaveChanges();
        using TestContext second = CreateContext(connection);
        OrdinaryItem other = await second.Set<OrdinaryItem>().SingleAsync();
        Assert.False(first.Entry(item).Metadata.FindProperty(nameof(item.Version))!.IsConcurrencyToken);
        item.Name = "First";
        first.SaveChanges();
        other.Name = "Second";
        await second.SaveChangesAsync();

        using TestContext verification = CreateContext(connection);
        OrdinaryItem persisted = await verification.Set<OrdinaryItem>().SingleAsync();
        Assert.Equal(99L, persisted.Version);
        Assert.Equal("Second", persisted.Name);
    }

    private static TestContext CreateContext(SqliteConnection connection, DbCommandInterceptor? interceptor = null)
    {
        DbContextOptionsBuilder<TestContext> options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection);
        if (interceptor != null)
        {
            options.AddInterceptors(interceptor);
        }
        return new TestContext(options.Options);
    }

    private sealed record RecordedCommand(string Sql, Dictionary<string, object?> Parameters);

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public List<RecordedCommand> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command)
        {
            Commands.Add(new RecordedCommand(command.CommandText,
                command.Parameters.Cast<DbParameter>().ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value)));
        }
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : SardanapalUnitOfWork(options)
    {
        public override Type[] GetDomainModels()
        {
            return [typeof(Item), typeof(AuditedItem), typeof(LogicalItem), typeof(LogicalAuditedItem), typeof(CustomItem), typeof(OrdinaryItem)];
        }

        protected override object GetCurrentUserKey()
        {
            return 42;
        }
    }

    private sealed class TestRepository<TModel>(TestContext context) : EFRepositoryBase<TestContext, int, TModel>(context)
        where TModel : class, IBaseEntityModel<int>, new()
    {
    }

    private sealed class DeleteValidationService(IEFDatabaseManager manager, TestRepository<Item> repository, Func<CancellationToken, Task> onValidated)
        : EFCrudServiceBase<IEFDatabaseManager, TestRepository<Item>, int, Item, object, object, object, object>(
            manager, repository, new MapperConfiguration(_ => { }).CreateMapper(), NullLogger.Instance)
    {
        protected override string ServiceName => nameof(DeleteValidationService);

        protected override IQueryable<Item> Search(IQueryable<Item> entities, object searchVM)
        {
            return entities;
        }

        protected override async ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
        {
            await onValidated(ct);
            return true;
        }
    }

    private sealed class Item : ConsistentEntityModelBase<int>
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class AuditedItem : ConsistentEntityModel<int, int>
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class LogicalItem : ConsistentLogical<int>
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class LogicalAuditedItem : ConsistentLogicalEntityModel<int, int>
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class CustomItem : BaseEntityModel<int>, IConsistentEntityModelBase
    {
        public string Name { get; set; } = string.Empty;

        public long Version { get; set; }
    }

    private sealed class OrdinaryItem : BaseEntityModel<int>
    {
        public string Name { get; set; } = string.Empty;

        public long Version { get; set; }
    }
}

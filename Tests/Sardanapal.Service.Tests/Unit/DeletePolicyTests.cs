using AutoMapper;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sardanapal.Contract.IRepository;
using Sardanapal.Contract.IService.ICrud;
using Sardanapal.Domain.Model;
using Sardanapal.Service.Repository;
using Sardanapal.ViewModel.Models;
using Sardanapal.ViewModel.Response;
using Xunit;

namespace Sardanapal.Service.Tests.Unit
{
    public class DeletePolicyTests
    {
        [Theory]
        [InlineData("crud")]
        [InlineData("retry")]
        [InlineData("cached")]
        [InlineData("memory-panel")]
        public async Task DeniedDeleteDoesNotWriteToRepositoryOrCache(string variant)
        {
            ItemRepository repository = new();
            ItemRepository cache = new();
            await repository.AddAsync(new() { Id = 1, Locked = true });
            await cache.AddAsync(new() { Id = 1, Locked = false });
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            IDeleteService<int> service = variant switch
            {
                "crud" => new Crud(repository, mapper),
                "retry" => new Retry(repository, mapper),
                "cached" => new Cached(repository, cache, mapper),
                _ => new MemoryPanel(repository, mapper)
            };

            IResponse<bool> denied = await service.CanDelete(1);
            Assert.True(denied.IsSuccess);
            Assert.False(denied.Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            Assert.NotNull(await repository.FetchByIdAsync(1));
            Assert.NotNull(await cache.FetchByIdAsync(1));

            (await repository.FetchByIdAsync(1)).Locked = false;
            Assert.True((await service.CanDelete(1)).Data);
            Assert.True((await service.Delete(1)).IsSuccess);
            Assert.Null(await repository.FetchByIdAsync(1));
            if (variant == "cached")
            {
                Assert.Null(await cache.FetchByIdAsync(1));
            }
        }

        [Fact]
        public async Task GuardedDeleteSerializesThePolicyAndMutationAgainstOtherWrites()
        {
            ItemRepository repository = new();
            await repository.AddAsync(new() { Id = 1, Locked = false });
            IMapper mapper = new MapperConfiguration(x => x.CreateMap<Model, Item>()).CreateMapper();
            BlockingCrud service = new(repository, mapper);

            Task<IResponse<bool>> delete = service.Delete(1);
            await service.PolicyRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Task<IResponse<bool>> edit = service.Edit(1, new() { Locked = true });
            Task<bool> update = repository.UpdateAsync(1, new() { Id = 1, Locked = true });

            try
            {
                Assert.False(edit.IsCompleted);
                Assert.False(update.IsCompleted);
                Assert.False((await repository.FetchByIdAsync(1)).Locked);
            }
            finally
            {
                service.AllowDelete.TrySetResult(true);
            }

            Assert.True((await delete.WaitAsync(TimeSpan.FromSeconds(5))).IsSuccess);
            Assert.Equal(StatusCode.NotExists, (await edit.WaitAsync(TimeSpan.FromSeconds(5))).StatusCode);
            Assert.False(await update.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Null(await repository.FetchByIdAsync(1));
        }

        [Fact]
        public async Task LegacyRepositoryPermitsUnrestrictedDeleteButNotCustomGuardWithoutWriteScope()
        {
            ICrudRepository<int, Item> repository = Substitute.For<ICrudRepository<int, Item>>();
            repository.FetchByIdAsync(1, Arg.Any<CancellationToken>()).Returns(new Item { Id = 1 });
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();

            LegacyGuardedCrud guarded = new(repository, mapper);
            Assert.True((await guarded.CanDelete(1)).Data);
            Assert.Equal(StatusCode.Failed, (await guarded.Delete(1)).StatusCode);
            await repository.DidNotReceive().DeleteAsync(1, Arg.Any<CancellationToken>());

            LegacyCrud standard = new(repository, mapper);
            Assert.True((await standard.Delete(1)).IsSuccess);
            await repository.Received(1).DeleteAsync(1, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task CachedDeleteLeavesAuthoritativeRecordWhenInvalidationFails()
        {
            ItemRepository repository = new();
            ItemRepository cache = new FailingDeleteRepository();
            await repository.AddAsync(new() { Id = 1, Locked = false });
            await cache.AddAsync(new() { Id = 1 });
            Cached service = new(repository, cache, new MapperConfiguration(_ => { }).CreateMapper());

            IResponse<bool> result = await service.Delete(1);

            Assert.Equal(StatusCode.Exception, result.StatusCode);
            Assert.False(result.Data);
            Assert.NotNull(await repository.FetchByIdAsync(1));
            Assert.NotNull(await cache.FetchByIdAsync(1));
        }

        [Fact]
        public async Task CachedDeleteSucceedsWhenCacheEntryIsAlreadyAbsent()
        {
            ItemRepository repository = new();
            ItemRepository cache = new();
            await repository.AddAsync(new() { Id = 1, Locked = false });
            Cached service = new(repository, cache, new MapperConfiguration(_ => { }).CreateMapper());

            Assert.True((await service.Delete(1)).IsSuccess);
            Assert.Null(await repository.FetchByIdAsync(1));
            Assert.Null(await cache.FetchByIdAsync(1));
        }

        [Fact]
        public async Task CachedDeleteFailureAfterInvalidationLeavesOnlyCacheMiss()
        {
            ItemRepository repository = new FailingDeleteRepository();
            ItemRepository cache = new();
            await repository.AddAsync(new() { Id = 1, Locked = false });
            await cache.AddAsync(new() { Id = 1 });
            Cached service = new(repository, cache, new MapperConfiguration(_ => { }).CreateMapper());

            Assert.Equal(StatusCode.Exception, (await service.Delete(1)).StatusCode);
            Assert.NotNull(await repository.FetchByIdAsync(1));
            Assert.Null(await cache.FetchByIdAsync(1));
        }

        private sealed class FailingDeleteRepository : ItemRepository
        {
            public override Task DeleteAsync(int key, CancellationToken ct = default)
            {
                throw new InvalidOperationException("Delete failed.");
            }
        }

        private sealed class BlockingCrud(ItemRepository repository, IMapper mapper)
            : CrudServiceBase<ItemRepository, int, Item, Model, Model, Model, Model>(
                repository, mapper, NullLogger.Instance)
        {
            public TaskCompletionSource<bool> PolicyRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> AllowDelete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            protected override string ServiceName => "BlockingCrud";
            public override async Task<IResponse<bool>> CanDelete(int id, CancellationToken ct = default)
            {
                IResponse<bool> result = await base.CanDelete(id, ct);
                PolicyRead.TrySetResult(true);
                await AllowDelete.Task.WaitAsync(ct);
                return result;
            }

            public override Task<IResponse<GridVM<int, T>>> GetAll<T>(
                GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
        }

        private class LegacyCrud(ICrudRepository<int, Item> repository, IMapper mapper)
            : CrudServiceBase<ICrudRepository<int, Item>, int, Item, Model, Model, Model, Model>(
                repository, mapper, NullLogger.Instance)
        {
            protected override string ServiceName => "LegacyCrud";
            public override Task<IResponse<GridVM<int, T>>> GetAll<T>(
                GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class LegacyGuardedCrud(ICrudRepository<int, Item> repository, IMapper mapper)
            : LegacyCrud(repository, mapper)
        {
            public override Task<IResponse<bool>> CanDelete(int id, CancellationToken ct = default)
            {
                return base.CanDelete(id, ct);
            }
        }

        public sealed class Item : BaseEntityModel<int>
        {
            public bool Locked { get; set; }
        }

        private sealed class Model
        {
            public bool Locked { get; set; }
        }
        private class ItemRepository : MemoryRepositoryBase<int, Item>;

        private sealed class Crud(ItemRepository repository, IMapper mapper)
            : CrudServiceBase<ItemRepository, int, Item, Model, Model, Model, Model>(repository, mapper, NullLogger.Instance)
        {
            protected override string ServiceName => "Crud";
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
            public override Task<IResponse<GridVM<int, T>>> GetAll<T>(GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class Retry(ItemRepository repository, IMapper mapper)
            : RetryCrudServiceBase<ItemRepository, int, Item, Model, Model, Model, Model, Model>(repository, mapper, NullLogger.Instance)
        {
            protected override string ServiceName => "Retry";
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
            public override Task<IResponse<GridVM<int, T>>> GetAll<T>(GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class Cached(ItemRepository repository, ItemRepository cache, IMapper mapper)
            : CachablePanelServiceBase<ItemRepository, ItemRepository, int, Item, Model, Model, Model, Model>(repository, mapper, cache, NullLogger.Instance)
        {
            protected override string ServiceName => "Cached";
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
            public override Task<IResponse<GridVM<int, T>>> GetAll<T>(GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
            public override Task<IResponse<GridVM<int, SelectOptionVM<int, object>>>> GetDictionary(GridSearchModelVM<int, Model> searchModel = null, CancellationToken ct = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class MemoryPanel(ItemRepository repository, IMapper mapper)
            : MemoryPanelServiceBase<ItemRepository, int, Item, Model, Model, Model, Model>(repository, mapper, NullLogger.Instance)
        {
            protected override string ServiceName => "MemoryPanel";
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
            protected override IEnumerable<Item> Search(IEnumerable<Item> entities, Model searchVM)
            {
                return entities;
            }
        }
    }
}

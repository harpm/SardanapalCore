using AutoMapper;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sardanapal.Contract.IModel;
using Sardanapal.RedisCache.Services;
using Sardanapal.ViewModel.Response;
using StackExchange.Redis;
using Xunit;

namespace Sardanapal.RedisCache.Tests.Unit
{
    public class CacheDeletePolicyTests
    {
        [Fact]
        public async Task DeniedDeleteDoesNotCallRedisHashDelete()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":true}");
            database.HashDeleteAsync("items", "1").Returns(true);
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper);

            Assert.False((await service.CanDelete(1)).Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            await database.DidNotReceive().HashDeleteAsync("items", "1");

            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false}");
            Assert.True((await service.Delete(1)).IsSuccess);
            await database.Received(1).HashDeleteAsync("items", "1");
        }

        [Fact]
        public async Task DeleteRespectsVirtualGetVisibility()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false}");
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper) { IsVisible = false };
            using CancellationTokenSource cancellation = new();

            Assert.Equal(StatusCode.NotExists, (await service.CanDelete(1, cancellation.Token)).StatusCode);
            Assert.Equal(StatusCode.NotExists, (await service.Delete(1, cancellation.Token)).StatusCode);
            Assert.Equal(cancellation.Token, service.LastGetCancellationToken);
            await database.DidNotReceive().HashGetAsync("items", "1");
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        public sealed class Item : ICacheModel<int>
        {
            public int Id { get; set; }
            public bool Locked { get; set; }
        }

        private sealed class ItemService(IDatabase database, IMapper mapper)
            : CacheService<Item, int, Item, Item, Item, Item>(Substitute.For<IConnectionMultiplexer>(), mapper, NullLogger.Instance)
        {
            public bool IsVisible { get; set; } = true;
            public CancellationToken LastGetCancellationToken { get; private set; }

            public override Task<IResponse<Item>> Get(int id, CancellationToken ct = default)
            {
                LastGetCancellationToken = ct;
                if (IsVisible)
                {
                    return base.Get(id, ct);
                }

                IResponse<Item> response = new Response<Item>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                response.Set(StatusCode.NotExists);
                return Task.FromResult(response);
            }

            protected override int expireTime { get; set; }
            protected override string key => "items";
            protected override IDatabase GetCurrentDatabase()
            {
                return database;
            }
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
        }
    }
}

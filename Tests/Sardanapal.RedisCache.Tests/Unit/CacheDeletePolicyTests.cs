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

        public sealed class Item : ICacheModel<int>
        {
            public int Id { get; set; }
            public bool Locked { get; set; }
        }

        private sealed class ItemService(IDatabase database, IMapper mapper)
            : CacheService<Item, int, Item, Item, Item, Item>(Substitute.For<IConnectionMultiplexer>(), mapper, NullLogger.Instance)
        {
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

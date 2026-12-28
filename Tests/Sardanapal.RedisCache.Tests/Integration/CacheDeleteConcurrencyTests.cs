using AutoMapper;
using Microsoft.Extensions.Logging.Abstractions;
using Sardanapal.Contract.IModel;
using Sardanapal.RedisCache.Services;
using Sardanapal.ViewModel.Response;
using StackExchange.Redis;
using Testcontainers.Redis;
using Xunit;

namespace Sardanapal.RedisCache.Tests.Integration
{
    public class CacheDeleteConcurrencyTests : IAsyncLifetime
    {
        private RedisContainer? _container;
        private IConnectionMultiplexer? _connection;

        public async Task InitializeAsync()
        {
            _container = new RedisBuilder().WithImage("redis:7.4").Build();
            await _container.StartAsync();
            _connection = await ConnectionMultiplexer.ConnectAsync(_container.GetConnectionString());
        }

        public async Task DisposeAsync()
        {
            _connection?.Dispose();
            if (_container is not null)
            {
                await _container.DisposeAsync();
            }
        }

        [DockerFact]
        public async Task DeleteHonorsPolicyAndRemovesAllowedRecord()
        {
            IDatabase database = _connection!.GetDatabase();
            RedisValue locked = "{\"Id\":1,\"Locked\":true}";
            RedisValue unlocked = "{\"Id\":1,\"Locked\":false}";
            await database.HashSetAsync("cache-delete-race", "1", locked);
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(_connection, mapper, (entity, ct) => Task.FromResult(!entity.Locked));

            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            Assert.Equal(locked, await database.HashGetAsync("cache-delete-race", "1"));
            await database.HashSetAsync("cache-delete-race", "1", unlocked);
            Assert.True((await service.Delete(1)).Data);
            Assert.True((await database.HashGetAsync("cache-delete-race", "1")).IsNull);
        }

        public sealed class Item : ICacheModel<int>
        {
            public int Id { get; set; }
            public bool Locked { get; set; }
        }

        private sealed class ItemService(IConnectionMultiplexer connection, IMapper mapper, Func<Item, CancellationToken, Task<bool>> policy)
            : CacheService<Item, int, Item, Item, Item, Item>(connection, mapper, NullLogger.Instance)
        {
            protected override int expireTime { get; set; }
            protected override string key => "cache-delete-race";

            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return new ValueTask<bool>(policy(entity, ct));
            }
        }
    }
}

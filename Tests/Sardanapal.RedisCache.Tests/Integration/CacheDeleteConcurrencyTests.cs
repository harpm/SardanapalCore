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
        public async Task DeleteRejectsRedisUpdateDuringPolicyCheck()
        {
            IDatabase database = _connection!.GetDatabase();
            RedisValue original = "{\"Id\":1,\"Locked\":false}";
            RedisValue updated = "{\"Id\":1,\"Locked\":true}";
            await database.HashSetAsync("cache-delete-race", "1", original);
            TaskCompletionSource policyStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource continuePolicy = new(TaskCreationOptions.RunContinuationsAsynchronously);
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(_connection, mapper, async (entity, ct) =>
            {
                policyStarted.TrySetResult();
                await continuePolicy.Task.WaitAsync(ct);
                return !entity.Locked;
            });

            Task<IResponse<bool>> deleting = service.Delete(1);
            try
            {
                await policyStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await database.HashSetAsync("cache-delete-race", "1", updated);
            }
            finally
            {
                continuePolicy.TrySetResult();
            }

            Assert.Equal(StatusCode.Failed, (await deleting).StatusCode);
            Assert.Equal(updated, await database.HashGetAsync("cache-delete-race", "1"));
            await database.HashSetAsync("cache-delete-race", "1", original);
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

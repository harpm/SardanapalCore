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
        public async Task DeniedPolicyDoesNotDelete()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":true}");
            ItemService service = new(database);

            Assert.False((await service.CanDelete(1)).Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        [Theory]
        [InlineData(true, StatusCode.Succeeded)]
        [InlineData(false, StatusCode.NotExists)]
        public async Task DeleteCallsVirtualPermissionOnceAndReturnsRedisResult(bool deleted, StatusCode expected)
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashDeleteAsync("items", "1").Returns(deleted);
            ItemService service = new(database) { CustomPermission = true };
            using CancellationTokenSource cancellation = new();

            IResponse<bool> result = await service.Delete(1, cancellation.Token);

            Assert.Equal(expected, result.StatusCode);
            Assert.Equal(deleted, result.Data);
            Assert.Equal(1, service.PermissionCalls);
            Assert.Equal(cancellation.Token, service.LastPermissionToken);
            await database.Received(1).HashDeleteAsync("items", "1");
            await database.DidNotReceive().HashGetAsync("items", "1");
        }

        [Fact]
        public async Task DeleteRespectsVirtualGetVisibility()
        {
            IDatabase database = Substitute.For<IDatabase>();
            ItemService service = new(database) { IsVisible = false };
            using CancellationTokenSource cancellation = new();

            Assert.Equal(StatusCode.NotExists, (await service.Delete(1, cancellation.Token)).StatusCode);
            Assert.Equal(cancellation.Token, service.LastGetToken);
            await database.DidNotReceive().HashGetAsync("items", "1");
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        [Fact]
        public async Task CancellationAfterPermissionPreventsDelete()
        {
            IDatabase database = Substitute.For<IDatabase>();
            using CancellationTokenSource cancellation = new();
            ItemService service = new(database) { CustomPermission = true, AfterPermission = cancellation.Cancel };

            IResponse<bool> result = await service.Delete(1, cancellation.Token);

            Assert.False(result.IsSuccess);
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        public sealed class Item : ICacheModel<int>
        {
            public int Id { get; set; }
            public bool Locked { get; set; }
        }

        private sealed class ItemService(IDatabase database)
            : CacheService<Item, int, Item, Item, Item, Item>(Substitute.For<IConnectionMultiplexer>(), new MapperConfiguration(_ => { }).CreateMapper(), NullLogger.Instance)
        {
            public bool IsVisible { get; set; } = true;
            public bool? CustomPermission { get; set; }
            public Action? AfterPermission { get; set; }
            public int PermissionCalls { get; private set; }
            public CancellationToken LastPermissionToken { get; private set; }
            public CancellationToken LastGetToken { get; private set; }
            protected override int expireTime { get; set; }
            protected override string key => "items";

            protected override IDatabase GetCurrentDatabase() => database;

            public override Task<IResponse<Item>> Get(int id, CancellationToken ct = default)
            {
                LastGetToken = ct;
                if (IsVisible)
                {
                    return base.Get(id, ct);
                }
                IResponse<Item> response = new Response<Item>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                response.Set(StatusCode.NotExists);
                return Task.FromResult(response);
            }

            public override Task<IResponse<bool>> CanDelete(int id, CancellationToken ct = default)
            {
                PermissionCalls++;
                LastPermissionToken = ct;
                if (CustomPermission is not bool allowed)
                {
                    return base.CanDelete(id, ct);
                }
                IResponse<bool> response = new Response<bool>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                response.Set(StatusCode.Succeeded, allowed);
                AfterPermission?.Invoke();
                return Task.FromResult(response);
            }

            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                return ValueTask.FromResult(!entity.Locked);
            }
        }
    }
}

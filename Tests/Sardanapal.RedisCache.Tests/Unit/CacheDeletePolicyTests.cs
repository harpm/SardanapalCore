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
        public async Task DeniedDeleteDoesNotCallRedisConditionalDelete()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":true}");
            database.ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>())
                .Returns(RedisResult.Create((RedisValue)1));
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper);

            Assert.False((await service.CanDelete(1)).Data);
            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            await database.DidNotReceive().ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>());
            await database.DidNotReceive().HashDeleteAsync("items", "1");

            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false}");
            Assert.True((await service.Delete(1)).IsSuccess);
            await database.Received(1).ScriptEvaluateAsync(Arg.Is<string>(script => script.Contains("HGET") && script.Contains("HDEL")),
                Arg.Is<RedisKey[]>(keys => keys.SequenceEqual(new RedisKey[] { "items" })),
                Arg.Is<RedisValue[]>(args => args.SequenceEqual(new RedisValue[] { "1", "{\"Id\":1,\"Locked\":false}" })));
            await database.DidNotReceive().HashDeleteAsync("items", "1");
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
            await database.DidNotReceive().ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>());
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        [Fact]
        public async Task ChangedRecordIsNotDeletedAfterPolicyAllowsOriginalValue()
        {
            IDatabase database = Substitute.For<IDatabase>();
            RedisValue stored = "{\"Id\":1,\"Locked\":false}";
            database.HashGetAsync("items", "1").Returns(_ => stored);
            database.ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>())
                .Returns(call =>
                {
                    RedisValue expected = call.Arg<RedisValue[]>()[1];
                    if (stored != expected)
                    {
                        return RedisResult.Create((RedisValue)(-1));
                    }
                    stored = RedisValue.Null;
                    return RedisResult.Create((RedisValue)1);
                });
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper)
            {
                AfterPolicy = () => stored = "{\"Id\":1,\"Locked\":true}"
            };

            IResponse<bool> result = await service.Delete(1);

            Assert.Equal(StatusCode.Failed, result.StatusCode);
            Assert.False(result.Data);
            Assert.Equal((RedisValue)"{\"Id\":1,\"Locked\":true}", stored);
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        [Fact]
        public async Task VisibilityCheckAndEntityPolicyUseSameSnapshot()
        {
            IDatabase database = Substitute.For<IDatabase>();
            RedisValue original = "{\"Id\":1,\"Locked\":false,\"Owner\":1}";
            RedisValue updated = "{\"Id\":1,\"Locked\":false,\"Owner\":2}";
            RedisValue stored = original;
            database.HashGetAsync("items", "1").Returns(_ => stored);
            database.ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>())
                .Returns(call =>
                {
                    RedisValue expected = call.Arg<RedisValue[]>()[1];
                    Assert.Equal(original, expected);
                    if (stored != expected)
                    {
                        return RedisResult.Create((RedisValue)(-1));
                    }
                    stored = RedisValue.Null;
                    return RedisResult.Create((RedisValue)1);
                });
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper)
            {
                RequiredOwner = 1,
                AfterGet = () => stored = updated
            };

            Assert.Equal(StatusCode.Failed, (await service.Delete(1)).StatusCode);
            Assert.Equal(updated, stored);
        }

        [Fact]
        public async Task CustomCanDeleteResponseDoesNotBypassEntityGuard()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":true}");
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper) { CustomPermission = () => true };

            Assert.Equal(StatusCode.Forbidden, (await service.Delete(1)).StatusCode);
            await database.DidNotReceive().ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>());
        }

        [Fact]
        public async Task CustomGetResponseIsRecheckedForVisibilityBeforeConditionalDelete()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false}");
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            int checks = 0;
            ItemService service = new(database, mapper) { PlainVisibility = () => ++checks == 1 };

            Assert.Equal(StatusCode.NotExists, (await service.Delete(1)).StatusCode);
            Assert.Equal(2, checks);
            await database.DidNotReceive().ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>());
        }

        [Fact]
        public async Task PermissionResponseDoesNotSerializeRawCacheSnapshot()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false,\"Private\":\"secret\"}");
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper);

            IResponse<bool> result = await service.CanDelete(1);
            string json = System.Text.Json.JsonSerializer.Serialize(result, result.GetType());
            Assert.True(result.Data);
            Assert.DoesNotContain("Snapshot", json);
            Assert.DoesNotContain("secret", json);
        }

        [Fact]
        public async Task DeletedRecordBetweenPolicyAndMutationReturnsNotExists()
        {
            IDatabase database = Substitute.For<IDatabase>();
            database.HashGetAsync("items", "1").Returns((RedisValue)"{\"Id\":1,\"Locked\":false}");
            database.ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>())
                .Returns(RedisResult.Create((RedisValue)0));
            IMapper mapper = new MapperConfiguration(_ => { }).CreateMapper();
            ItemService service = new(database, mapper);

            Assert.Equal(StatusCode.NotExists, (await service.Delete(1)).StatusCode);
            await database.DidNotReceive().HashDeleteAsync("items", "1");
        }

        public sealed class Item : ICacheModel<int>
        {
            public int Id { get; set; }
            public bool Locked { get; set; }
            public int Owner { get; set; }
        }

        private sealed class ItemService(IDatabase database, IMapper mapper)
            : CacheService<Item, int, Item, Item, Item, Item>(Substitute.For<IConnectionMultiplexer>(), mapper, NullLogger.Instance)
        {
            public bool IsVisible { get; set; } = true;
            public Action? AfterPolicy { get; set; }
            public Action? AfterGet { get; set; }
            public int? RequiredOwner { get; set; }
            public Func<bool>? PlainVisibility { get; set; }
            public Func<bool>? CustomPermission { get; set; }
            public CancellationToken LastGetCancellationToken { get; private set; }

            public override async Task<IResponse<Item>> Get(int id, CancellationToken ct = default)
            {
                LastGetCancellationToken = ct;
                if (PlainVisibility is not null)
                {
                    IResponse<Item> plain = new Response<Item>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                    if (PlainVisibility())
                    {
                        plain.Set(StatusCode.Succeeded, new Item { Id = id });
                    }
                    else
                    {
                        plain.Set(StatusCode.NotExists);
                    }
                    return plain;
                }
                if (IsVisible)
                {
                    IResponse<Item> item = await base.Get(id, ct);
                    if (item.IsSuccess && RequiredOwner is int owner && item.Data.Owner != owner)
                    {
                        item.Set(StatusCode.NotExists);
                    }
                    AfterGet?.Invoke();
                    return item;
                }

                IResponse<Item> response = new Response<Item>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                response.Set(StatusCode.NotExists);
                return response;
            }

            public override Task<IResponse<bool>> CanDelete(int id, CancellationToken ct = default)
            {
                if (CustomPermission is null)
                {
                    return base.CanDelete(id, ct);
                }
                IResponse<bool> custom = new Response<bool>(ServiceName, OperationType.Fetch, NullLogger.Instance);
                custom.Set(StatusCode.Succeeded, CustomPermission());
                return Task.FromResult(custom);
            }

            protected override int expireTime { get; set; }
            protected override string key => "items";
            protected override IDatabase GetCurrentDatabase()
            {
                return database;
            }
            protected override ValueTask<bool> CanDeleteEntityAsync(Item entity, CancellationToken ct)
            {
                bool allowed = !entity.Locked;
                AfterPolicy?.Invoke();
                return ValueTask.FromResult(allowed);
            }
        }
    }
}

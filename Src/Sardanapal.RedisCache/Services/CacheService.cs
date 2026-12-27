using AutoMapper;
using System.Text.Json;
using StackExchange.Redis;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.ViewModel.Response;
using Sardanapal.ViewModel.Models;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.Attributes;
using Sardanapal.Localization;
using Sardanapal.Share.Extensions;
using Sardanapal.Share.Filters;
using Sardanapal.Share.Helpers;
using System.Linq.Expressions;

namespace Sardanapal.RedisCache.Services;

public abstract class CacheService<TModel, TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    : ICacheService<TModel, TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    where TModel : IBaseEntityModel<TKey>, new()
    where TKey : IEquatable<TKey>, IComparable<TKey>
    where TSearchVM : class, new()
    where TVM : class, ICacheModel<TKey>, new()
    where TNewVM : class, ICacheModel<TKey>, new()
    where TEditableVM : class, ICacheModel<TKey>, new()
{
    public virtual string ServiceName => "ServiceName";

    protected IConnectionMultiplexer connMultiplexer { get; set; }
    protected IMapper mapper { get; set; }
    protected readonly ILogger _logger;


    protected abstract int expireTime { get; set; }
    protected abstract string key { get; }

    protected RedisKey rKey
    {
        get
        {
            return new RedisKey(key);
        }
    }

    public CacheService(IConnectionMultiplexer _connectionMultiplexer, IMapper _mapper, ILogger logger)
    {
        connMultiplexer = _connectionMultiplexer;
        mapper = _mapper;
        this._logger = logger;
    }

    protected virtual IDatabase GetCurrentDatabase()
    {
        return connMultiplexer.GetDatabase();
    }

    protected async virtual Task<IEnumerable<TModel>> InternalGetAll()
    {
        var result = Enumerable.Empty<TModel>();

        var items = await GetCurrentDatabase().HashGetAllAsync(rKey);

        if (items != null && items.Length > 0)
        {
            result = items.Select(x => JsonSerializer.Deserialize<TModel>(x.Value));
        }

        return result;
    }

    protected virtual IEnumerable<TModel> Search(IEnumerable<TModel> list, TSearchVM model, CancellationToken ct = default)
    {
        return list;
    }

    protected virtual IEnumerable<TModel> ApplyGridFilters(IEnumerable<TModel> list, GridSearchModelVM<TKey, TSearchVM> model)
    {
        Expression<Func<TModel, bool>>? filterPredicate = FilterExpressionBuilder.Build<TModel>(model.Filter);

        if (filterPredicate is not null)
        {
            list = list.Where(filterPredicate.Compile());
        }

        Expression<Func<TModel, bool>>? dynamicPredicate = FilterExpressionBuilder.BuildDynamicSearch<TModel>(model.DynamicField);

        if (dynamicPredicate is not null)
        {
            list = list.Where(dynamicPredicate.Compile());
        }

        return list;
    }

    public virtual async Task<IResponse<TVM>> Get(TKey id, CancellationToken ct = default)
    {
        CheckedSnapshotResponse<TVM> result = new(GetType().Name, _logger);

        await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            RedisValue snapshot = await GetCurrentDatabase()
                .HashGetAsync(rKey, new RedisValue(id.ToString()));
            ct.ThrowIfCancellationRequested();
            string item = snapshot;

            if (!string.IsNullOrWhiteSpace(item))
            {
                TModel model = JsonSerializer.Deserialize<TModel>(item);
                TVM value = mapper.Map<TVM>(model);
                result.Snapshot = snapshot;
                result.Set(StatusCode.Succeeded, value);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });
        return result;
    }

    public virtual async Task<IResponse<GridVM<TKey, T>>> GetAll<T>(GridSearchModelVM<TKey, TSearchVM> model = null, CancellationToken ct = default)
        where T : class
    {
        var result = new Response<GridVM<TKey, T>>(GetType().Name, OperationType.Fetch, _logger);

        return await result.FillAsync(async () =>
        {
            if (model is null)
                model = new();
            if (model.Fields is null)
                model.Fields = new();

            var resultValue = new GridVM<TKey, T>(model);
            var items = ApplyGridFilters(await InternalGetAll(), model);
            var list = Search(items, model.Fields)
                .Select(x => mapper.Map<T>(x))
                .SelectDynamicColumns(model.Columns);

            resultValue.SearchModel.TotalCount = items.Count();
            resultValue.List = list.ToList();

            result.Set(StatusCode.Succeeded, resultValue!);
        });
    }

    public virtual async Task<IResponse<TKey>> Add(TNewVM model, CancellationToken ct = default)
    {
        var result = new Response<TKey>(GetType().Name, OperationType.Add, _logger);

        return await result.FillAsync(async () =>
        {
            TKey newId = model.Id;

            var newItem = mapper.Map<TNewVM, TModel>(model);

            var added = await GetCurrentDatabase().HashSetAsync(rKey
                , new RedisValue(newId.ToString())
                , new RedisValue(JsonSerializer.Serialize(newItem)));

            await SetExpiry(newId);

            result.Set(StatusCode.Succeeded, newId);
        });
    }

    public virtual async Task<IResponse<TKey>> Add(TModel model, CancellationToken ct = default)
    {
        var result = new Response<TKey>(GetType().Name, OperationType.Add, _logger);

        return await result.FillAsync(async () =>
        {
            TKey newId = model.Id;
            var added = await GetCurrentDatabase().HashSetAsync(rKey
                , new RedisValue(newId.ToString())
                , new RedisValue(JsonSerializer.Serialize(model)));

            await SetExpiry(newId);

            if (added)
                result.Set(StatusCode.Succeeded, newId);
            else
                result.Set(StatusCode.Failed);
        });
    }

    public virtual async Task<IResponse<TEditableVM>> GetEditable(TKey id, CancellationToken ct = default)
    {
        var result = new Response<TEditableVM>(GetType().Name, OperationType.Fetch, _logger);

        return await result.FillAsync(async () =>
        {
            string item = await GetCurrentDatabase()
                .HashGetAsync(rKey, new RedisValue(id.ToString()));

            if (!string.IsNullOrWhiteSpace(item))
            {
                var model = mapper.Map<TEditableVM>(JsonSerializer.Deserialize<TModel>(item));
                result.Set(StatusCode.Succeeded, model);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });
    }

    public virtual async Task<IResponse<bool>> Edit(TKey id, TEditableVM model, CancellationToken ct = default)
    {
        var result = new Response<bool>(GetType().Name, OperationType.Edit, _logger);

        return await result.FillAsync(async () =>
        {
            var idValue = new RedisValue(id.ToString());

            string oldJson = await GetCurrentDatabase()
                .HashGetAsync(rKey, idValue);

            if (!string.IsNullOrWhiteSpace(oldJson))
            {
                var existingValue = JsonSerializer.Deserialize<TModel>(oldJson);
                mapper.Map(model, existingValue);

                var value = await GetCurrentDatabase()
                    .HashSetAsync(rKey
                        , idValue
                        , new RedisValue(JsonSerializer.Serialize(existingValue)));

                result.Set(StatusCode.Succeeded, value);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });
    }

    protected virtual ValueTask<bool> CanDeleteEntityAsync(TModel entity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(true);
    }

    private sealed class CheckedSnapshotResponse<TValue>(string serviceName, ILogger logger)
        : Response<TValue>(serviceName, OperationType.Fetch, logger)
    {
        // Internal evidence only. Do not expose cached JSON in the public response payload.
        internal RedisValue Snapshot { get; set; }
    }

    public virtual Task<IResponse<bool>> CanDelete(TKey id, CancellationToken ct = default)
    {
        return CheckDeletePermission(id, ct);
    }

    private async Task<IResponse<bool>> CheckDeletePermission(TKey id, CancellationToken ct)
    {
        CheckedSnapshotResponse<bool> result = new(ServiceName, _logger);
        return await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            IResponse<TVM> visible = await Get(id, ct);
            if (!visible.IsSuccess)
            {
                result.Set(visible.StatusCode, visible.DeveloperMessages, visible.UserMessage);
                return;
            }

            ct.ThrowIfCancellationRequested();
            RedisValue snapshot;
            if (visible is CheckedSnapshotResponse<TVM> checkedVisibility && !checkedVisibility.Snapshot.IsNull)
            {
                // The normal virtual Get path provides the exact value whose visibility was checked.
                snapshot = checkedVisibility.Snapshot;
            }
            else
            {
                // Custom Get implementations can return their own response. Recheck visibility
                // after capturing the value so the conditional delete cannot use a later record.
                snapshot = await GetCurrentDatabase().HashGetAsync(rKey, new RedisValue(id.ToString()));
                IResponse<TVM> rechecked = await Get(id, ct);
                if (!rechecked.IsSuccess)
                {
                    result.Set(rechecked.StatusCode, rechecked.DeveloperMessages, rechecked.UserMessage);
                    return;
                }
                if (rechecked is CheckedSnapshotResponse<TVM> latest && latest.Snapshot != snapshot)
                {
                    result.Set(StatusCode.Failed, [], "The entity changed while checking deletion. Try again.");
                    return;
                }
            }
            string item = snapshot;
            if (string.IsNullOrWhiteSpace(item) || JsonSerializer.Deserialize<TModel>(item) is not TModel entity)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
                return;
            }

            bool allowed = await CanDeleteEntityAsync(entity, ct);
            ct.ThrowIfCancellationRequested();
            if (allowed)
            {
                result.Snapshot = snapshot;
            }
            result.Set(StatusCode.Succeeded, allowed);
        });
    }

    private static bool CheckDeletionResult(IResponse<bool> permission, IResponse<bool> result)
    {
        if (!permission.IsSuccess)
        {
            result.Set(permission.StatusCode, permission.DeveloperMessages, permission.UserMessage);
            return false;
        }

        if (!permission.Data)
        {
            result.Set(StatusCode.Forbidden, [], "The entity cannot be deleted.");
            return false;
        }

        return true;
    }

    public virtual async Task<IResponse<bool>> Delete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(GetType().Name, OperationType.Delete, _logger);
        return await result.FillAsync(async () =>
        {
            IResponse<bool> permission = await CanDelete(id, ct);
            if (!CheckDeletionResult(permission, result))
            {
                return;
            }

            RedisValue snapshot;
            if (permission is CheckedSnapshotResponse<bool> checkedPermission && !checkedPermission.Snapshot.IsNull)
            {
                snapshot = checkedPermission.Snapshot;
            }
            else
            {
                // An override may return its own response. Obtain an exact guarded value,
                // then recheck the custom permission before attempting the conditional remove.
                IResponse<bool> basePermission = await CheckDeletePermission(id, ct);
                if (!CheckDeletionResult(basePermission, result))
                {
                    return;
                }
                snapshot = ((CheckedSnapshotResponse<bool>)basePermission).Snapshot;
                IResponse<bool> checkedOverride = await CanDelete(id, ct);
                if (!CheckDeletionResult(checkedOverride, result))
                {
                    return;
                }
                if (checkedOverride is CheckedSnapshotResponse<bool> latest && latest.Snapshot != snapshot)
                {
                    result.Set(StatusCode.Failed, [], "The entity changed while checking deletion. Try again.");
                    return;
                }
            }

            ct.ThrowIfCancellationRequested();
            // Redis executes the comparison and removal as one operation. An edit that
            // changes the field after the asynchronous policy check invalidates deletion.
            const string script = """
                local current = redis.call('HGET', KEYS[1], ARGV[1])
                if not current then return 0 end
                if current ~= ARGV[2] then return -1 end
                return redis.call('HDEL', KEYS[1], ARGV[1])
                """;
            int deleted = (int)await GetCurrentDatabase().ScriptEvaluateAsync(script,
                [rKey], [new RedisValue(id.ToString()), snapshot]);
            if (deleted == -1)
            {
                result.Set(StatusCode.Failed, [], "The entity changed while checking deletion. Try again.");
                return;
            }
            result.Set(deleted == 1 ? StatusCode.Succeeded : StatusCode.NotExists, deleted == 1);
        });
    }

    public virtual async Task<IResponse<GridVM<TKey, SelectOptionVM<TKey, object>>>> GetDictionary(GridSearchModelVM<TKey, TSearchVM> model = null, CancellationToken ct = default)
    {
        var result = new Response<GridVM<TKey, SelectOptionVM<TKey, object>>>(GetType().Name, OperationType.Fetch, _logger);

        return await result.FillAsync(async () =>
        {
            if (model is null)
                model = new();
            if (model.Fields is null)
                model.Fields = new();

            var resultValue = new GridVM<TKey, SelectOptionVM<TKey, object>>(model);
            var items = ApplyGridFilters(await InternalGetAll(), model);

            // TODO: Needs test
            var list = Search(items, model.Fields)
                .Select(x => mapper.Map<SelectOptionVM<TKey, object>>(x));

            resultValue.List = list.ToList();

            result.Set(StatusCode.Succeeded, resultValue!);
        });
    }

    public virtual async Task<IResponse<string>> ResolveTitle(TKey id, CancellationToken ct = default)
    {
        var result = new Response<string>(GetType().Name, OperationType.Fetch, _logger);

        return await result.FillAsync(async () =>
        {
            string item = await GetCurrentDatabase()
                .HashGetAsync(rKey, new RedisValue(id.ToString()));

            if (string.IsNullOrWhiteSpace(item))
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
                return;
            }

            var model = JsonSerializer.Deserialize<TModel>(item);

            if (model == null)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
            else if (EntityTitle.TryRead(model, out string title, out string error))
            {
                result.Set(StatusCode.Succeeded, title);
            }
            else
            {
                result.Set(StatusCode.Failed, [error], error);
            }
        });
    }

    public virtual async Task<IResponse<byte[]>> GetExcel<T>(GridSearchModelVM<TKey, TSearchVM> model = null, CancellationToken ct = default)
        where T : class
    {
        var result = new Response<byte[]>(GetType().Name, OperationType.Fetch, _logger);

        return await result.FillAsync(async () =>
        {
            GridSearchModelVM<TKey, TSearchVM> exportModel = model is null
                ? new GridSearchModelVM<TKey, TSearchVM>()
                : model with { PageSize = 0, PageIndex = 0 };

            IResponse<GridVM<TKey, T>> grid = await GetAll<T>(exportModel, ct);

            if (!grid.IsSuccess)
            {
                result.Set(grid.StatusCode, grid.DeveloperMessages ?? [], grid.UserMessage);
                return;
            }

            byte[] excel = ExcelHelper.ToExcel(grid.Data?.List, exportModel.Columns);

            result.Set(StatusCode.Succeeded, excel);
        });
    }

    protected virtual async Task SetExpiry(TKey uniqueId)
    {
        if (expireTime > 0)
        {
            await GetCurrentDatabase().ExecuteAsync("HEXPIRE", key, (long)(expireTime * 60), "FIELDS", 1, new RedisValue(uniqueId.ToString()));
        }
    }
}

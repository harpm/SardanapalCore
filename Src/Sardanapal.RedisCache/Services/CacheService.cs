using AutoMapper;
using System.Text.Json;
using System.Linq.Expressions;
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
        Response<TVM> result = new(GetType().Name, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            string item = await GetCurrentDatabase()
                .HashGetAsync(rKey, new RedisValue(id.ToString()));
            ct.ThrowIfCancellationRequested();

            if (!string.IsNullOrWhiteSpace(item))
            {
                TModel model = JsonSerializer.Deserialize<TModel>(item);
                TVM value = mapper.Map<TVM>(model);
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

    public virtual async Task<IResponse<bool>> CanDelete(TKey id, CancellationToken ct = default)
    {
        Response<bool> result = new(ServiceName, OperationType.Fetch, _logger);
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
            string item = await GetCurrentDatabase().HashGetAsync(rKey, new RedisValue(id.ToString()));
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(item) || JsonSerializer.Deserialize<TModel>(item) is not TModel entity)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
                return;
            }

            bool allowed = await CanDeleteEntityAsync(entity, ct);
            ct.ThrowIfCancellationRequested();
            result.Set(StatusCode.Succeeded, allowed);
        });
    }

    public virtual async Task<IResponse<bool>> Delete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(GetType().Name, OperationType.Delete, _logger);
        return await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            IResponse<bool> permission = await CanDelete(id, ct);
            if (!permission.IsSuccess)
            {
                permission.ConvertTo<bool>(result);
                return;
            }

            if (!permission.Data)
            {
                result.Set(StatusCode.Forbidden, [], Messages.DeleteNotAllowed);
                return;
            }

            ct.ThrowIfCancellationRequested();
            bool deleted = await GetCurrentDatabase().HashDeleteAsync(rKey, new RedisValue(id.ToString()));
            result.Set(deleted ? StatusCode.Succeeded : StatusCode.NotExists, deleted);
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

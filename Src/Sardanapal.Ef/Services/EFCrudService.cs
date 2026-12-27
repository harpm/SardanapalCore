
using AutoMapper;
using AutoMapper.QueryableExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.Contract.IModel;
using Sardanapal.Ef.Repository;
using Sardanapal.Contract.IService;
using Sardanapal.Ef.Helper;
using Sardanapal.Localization;
using Sardanapal.ViewModel.Models;
using Sardanapal.ViewModel.Response;
using System.Data;

namespace Sardanapal.Service;

public abstract class EFCrudServiceBase<TEFDatabaseManager, TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    : ICrudService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    where TEFDatabaseManager : IEFDatabaseManager
    where TRepository : IEFCrudRepository<TKey, TEntity>
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TEntity : class, IBaseEntityModel<TKey>, new()
    where TSearchVM : class, new()
    where TVM : class, new()
    where TNewVM : class, new()
    where TEditableVM : class, new()
{
    private static readonly bool _isStatable = typeof(TEntity).GetInterfaces()
        .Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IStatableEntity<>));

    protected abstract string ServiceName { get; }
    protected readonly TRepository _repository;
    protected readonly TEFDatabaseManager _dbManager;
    protected readonly IMapper _mapper;
    protected readonly ILogger _logger;

    protected EFCrudServiceBase(TEFDatabaseManager dbManager, TRepository repository, IMapper mapper, ILogger logger)
    {
        this._dbManager = dbManager;
        this._repository = repository;
        this._mapper = mapper;
        this._logger = logger;
    }

    protected abstract IQueryable<TEntity> Search(IQueryable<TEntity> entities, TSearchVM searchVM);


    protected virtual Task FillEntityKey(TEntity entity)
    {
        return Task.CompletedTask;
    }

    public virtual async Task<IResponse<TKey>> Add(TNewVM model, CancellationToken ct = default)
    {
        IResponse<TKey> result = new Response<TKey>(ServiceName, OperationType.Add, _logger);

        await result.FillAsync(async () =>
        {
            var entityModel = _mapper.Map<TNewVM, TEntity>(model);
            await FillEntityKey(entityModel);
            await _repository.AddAsync(entityModel, ct);
            await _dbManager.SaveChangesAsync(ct);
            result.Set(StatusCode.Succeeded, entityModel.Id);
        });

        return result;
    }

    public virtual async Task<IResponse<TVM>> Get(TKey id, CancellationToken ct = default)
    {
        IResponse<TVM> result = new Response<TVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var model = await _repository.FetchAll(ct)
                .AsNoTracking()
                .Where(x => x.Id.Equals(id))
                .ProjectTo<TVM>(_mapper.ConfigurationProvider)
                .FirstOrDefaultAsync();

            if (model != null)
            {
                result.Set(StatusCode.Succeeded, model);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });

        return result;
    }

    public virtual async Task<IResponse<GridVM<TKey, T>>> GetAll<T>(GridSearchModelVM<TKey, TSearchVM> searchModel = null
        , CancellationToken ct = default)
        where T : class
    {
        IResponse<GridVM<TKey, T>> result = new Response<GridVM<TKey, T>>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            if (searchModel is null)
                searchModel = new();
            if (searchModel.Fields is null)
                searchModel.Fields = new();

            var data = new GridVM<TKey, T>(searchModel);

            var entities = await _repository.FetchAllAsync(ct);
            entities = entities.ApplyFilters(searchModel);
            entities = Search(entities, searchModel.Fields);

            data.SearchModel.TotalCount = await entities.CountAsync(ct);

            var list = await QueryHelper.Search(entities, searchModel)
                .ProjectTo<T>(_mapper.ConfigurationProvider)
                .SelectDynamicColumns(searchModel.Columns)
                .ToListAsync(ct);
            data.List = list;

            result.Set(StatusCode.Succeeded, data);
        });

        return result;
    }

    public virtual async Task<IResponse<TEditableVM>> GetEditable(TKey id, CancellationToken ct = default)
    {
        IResponse<TEditableVM> result = new Response<TEditableVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var model = await _repository.FetchAll(ct)
                .AsNoTracking()
                .Where(x => x.Id.Equals(id))
                .ProjectTo<TEditableVM>(_mapper.ConfigurationProvider)
                .FirstOrDefaultAsync();

            if (model != null)
            {
                result.Set(StatusCode.Succeeded, model);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });

        return result;
    }

    protected virtual ValueTask<bool> CanEditEntityAsync(TEntity entity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // A stateful entity must use a statable service with an injected state machine.
        return ValueTask.FromResult(!_isStatable);
    }

    protected virtual void MapEditableEntity(TEditableVM model, TEntity entity)
    {
        _mapper.Map(model, entity);
    }

    public virtual async Task<IResponse<bool>> Edit(TKey id, TEditableVM Model, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Edit, _logger);

        await result.FillAsync(async () =>
        {
            var entity = await _repository.FetchByIdAsync(id, ct);
            if (entity != null)
            {
                if (!await CanEditEntityAsync(entity, ct))
                {
                    result.Set(StatusCode.Forbidden, [], Messages.EditNotAllowed);
                    return;
                }

                try
                {
                    MapEditableEntity(Model, entity);
                }
                catch (StateEditNotAllowedException)
                {
                    result.Set(StatusCode.Forbidden, [], Messages.StateEditNotAllowed);
                    return;
                }
                var data = await _repository.UpdateAsync(id, entity, ct);
                await _dbManager.SaveChangesAsync(ct);
                result.Set(data ? StatusCode.Succeeded : StatusCode.Failed, data);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });

        return result;
    }

    protected virtual ValueTask<bool> CanDeleteEntityAsync(TEntity entity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(!_isStatable);
    }

    public virtual async Task<IResponse<bool>> CanDelete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Fetch, _logger);
        await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            TEntity? entity = await _repository.FetchAll(ct).AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.Id.Equals(id), ct);
            if (entity is null)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
                return;
            }

            result.Set(StatusCode.Succeeded, await CanDeleteEntityAsync(entity, ct));
        });
        return result;
    }

    public virtual async Task<IResponse<bool>> Delete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Delete, _logger);

        await result.FillAsync(async () =>
        {
            // The permission query and deletion must share a serializable transaction.
            if (_dbManager.HasActiveTransaction && _dbManager.CurrentTransactionIsolationLevel != IsolationLevel.Serializable)
            {
                throw new InvalidOperationException("The active transaction must use Serializable isolation.");
            }

            await using IDbContextTransaction? transaction = _dbManager.HasActiveTransaction
                ? null
                : await _dbManager.CreatTransactionAsync(IsolationLevel.Serializable, ct);
            IResponse<bool> permission = await CanDelete(id, ct);
            if (!permission.IsSuccess)
            {
                result.Set(permission.StatusCode, permission.DeveloperMessages, permission.UserMessage);
                return;
            }

            if (!permission.Data)
            {
                result.Set(StatusCode.Forbidden, [], Messages.DeleteNotAllowed);
                return;
            }

            ct.ThrowIfCancellationRequested();
            await _repository.DeleteAsync(id, ct);
            await _dbManager.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            result.Set(StatusCode.Succeeded, true);
        });

        return result;
    }
}


using AutoMapper;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IRepository;
using Sardanapal.Contract.IService;
using Sardanapal.Localization;
using Sardanapal.Service.Utilities;
using Sardanapal.ViewModel.Models;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service;

public abstract class CrudServiceBase<TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    : ICrudService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    where TRepository : ICrudRepository<TKey, TEntity>
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TEntity : class, IBaseEntityModel<TKey>, new()
    where TSearchVM : class, new()
    where TVM : class, new()
    where TNewVM : class, new()
    where TEditableVM : class, new()
{
    protected abstract string ServiceName { get; }
    protected readonly TRepository _repository;
    protected readonly IMapper _mapper;
    protected readonly ILogger _logger;

    protected CrudServiceBase(TRepository repository, IMapper mapper, ILogger logger)
    {
        this._repository = repository;
        this._mapper = mapper;
        this._logger = logger;
    }

    public virtual async Task<IResponse<TKey>> Add(TNewVM model, CancellationToken ct = default)
    {
        IResponse<TKey> result = new Response<TKey>(ServiceName, OperationType.Add, _logger);

        await result.FillAsync(async () =>
        {
            var entityModel = _mapper.Map<TNewVM, TEntity>(model);
            await _repository.AddAsync(entityModel, ct);
            result.Set(StatusCode.Succeeded, entityModel.Id);
        });

        return result;
    }

    public virtual async Task<IResponse<TVM>> Get(TKey id, CancellationToken ct = default)
    {
        IResponse<TVM> result = new Response<TVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var fetchModel = await _repository.FetchByIdAsync(id, ct);

            if (fetchModel != null)
            {
                TVM model = _mapper.Map<TEntity, TVM>(fetchModel);
                result.Set(StatusCode.Succeeded, model);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });

        return result;
    }

    public abstract Task<IResponse<GridVM<TKey, T>>> GetAll<T>(GridSearchModelVM<TKey, TSearchVM> searchModel = null, CancellationToken ct = default) where T : class;

    public virtual async Task<IResponse<TEditableVM>> GetEditable(TKey id, CancellationToken ct = default)
    {
        IResponse<TEditableVM> result = new Response<TEditableVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var fetchModel = await _repository.FetchByIdAsync(id, ct);

            if (fetchModel != null)
            {
                TEditableVM model = _mapper.Map<TEntity, TEditableVM>(fetchModel);
                result.Set(StatusCode.Succeeded, model);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        });

        return result;
    }

    public virtual async Task<IResponse<bool>> Edit(TKey id, TEditableVM model, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Edit, _logger);

        await result.FillAsync(() => RepositoryMutationPolicy.ExecuteWriteAsync(_repository, async token =>
        {
            var entity = await _repository.FetchByIdAsync(id, token);
            if (entity != null)
            {
                _mapper.Map<TEditableVM, TEntity>(model, entity);
                var data = await _repository.UpdateAsync(id, entity, token);

                result.Set(data ? StatusCode.Succeeded : StatusCode.Failed, data);
            }
            else
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
        }, ct));

        return result;
    }

    protected virtual ValueTask<bool> CanDeleteEntityAsync(TEntity entity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(true);
    }

    public virtual async Task<IResponse<bool>> CanDelete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Fetch, _logger);
        await result.FillAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            TEntity entity = await _repository.FetchByIdAsync(id, ct);
            if (entity is null)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
                return;
            }

            result.Set(StatusCode.Succeeded, await CanDeleteEntityAsync(entity, ct));
        });
        return result;
    }

    protected Task DeleteWithinPolicyAsync(TKey id, IResponse<bool> result, CancellationToken ct,
        Func<CancellationToken, Task>? beforeDelete = null)
    {
        bool hasCustomPolicy = RepositoryMutationPolicy.HasCustomDeletePolicy(GetType(),
            typeof(CrudServiceBase<TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>),
            typeof(TKey), typeof(TEntity));
        return RepositoryMutationPolicy.DeleteAsync(_repository, id, CanDelete, hasCustomPolicy, result, ct, beforeDelete);
    }

    public virtual async Task<IResponse<bool>> Delete(TKey id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Delete, _logger);
        await result.FillAsync(() => DeleteWithinPolicyAsync(id, result, ct));
        return result;
    }
}

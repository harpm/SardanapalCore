
using AutoMapper;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IRepository;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.Attributes;
using Sardanapal.Localization;
using Sardanapal.Service.Utilities;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service;

public abstract class CachablePanelServiceBase<TRepository, TCacheRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    : PanelServiceBase<TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    , IPanelService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    where TRepository : ICrudRepository<TKey, TEntity>
    where TCacheRepository : ICrudRepository<TKey, TEntity>
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TEntity : class, IBaseEntityModel<TKey>, new()
    where TSearchVM : class, new()
    where TVM : class, new()
    where TNewVM : class, new()
    where TEditableVM : class, new()
{
    protected readonly TCacheRepository _cacheRepository;

    protected CachablePanelServiceBase(TRepository repository
        , IMapper mapper
        , TCacheRepository cacheRepository
        , ILogger logger)
        : base(repository, mapper, logger)
    {
        _cacheRepository = cacheRepository;
    }

    public override async Task<IResponse<TKey>> Add(TNewVM Model, CancellationToken ct = default)
    {
        IResponse<TKey> result = new Response<TKey>(ServiceName, OperationType.Add, _logger);

        await result.FillAsync(() => RepositoryMutationPolicy.ExecuteWriteAsync(_repository, async token =>
        {
            var entityModel = _mapper.Map<TNewVM, TEntity>(Model);
            await _repository.AddAsync(entityModel, token);

            await _cacheRepository.AddAsync(entityModel, token);

            result.Set(StatusCode.Succeeded, entityModel.Id);
        }, ct));

        return result;
    }

    public override async Task<IResponse<TVM>> Get(TKey Id, CancellationToken ct = default)
    {
        IResponse<TVM> result = new Response<TVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var fetchModel = await _cacheRepository.FetchByIdAsync(Id, ct);

            if (fetchModel == null)
            {
                fetchModel = await _repository.FetchByIdAsync(Id, ct);
            }

            TVM model = _mapper.Map<TEntity, TVM>(fetchModel);
            result.Set(StatusCode.Succeeded, model);
        });

        return result;
    }

    public override async Task<IResponse<string>> ResolveTitle(TKey Id, CancellationToken ct = default)
    {
        IResponse<string> result = new Response<string>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var entity = await _cacheRepository.FetchByIdAsync(Id, ct);

            if (entity == null)
            {
                entity = await _repository.FetchByIdAsync(Id, ct);
            }

            if (entity == null)
            {
                result.Set(StatusCode.NotExists, [], Messages.NotExist);
            }
            else if (EntityTitle.TryRead(entity, out string title, out string error))
            {
                result.Set(StatusCode.Succeeded, title);
            }
            else
            {
                result.Set(StatusCode.Failed, [error], error);
            }
        });

        return result;
    }

    public override async Task<IResponse<TEditableVM>> GetEditable(TKey Id, CancellationToken ct = default)
    {
        IResponse<TEditableVM> result = new Response<TEditableVM>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            var fetchModel = await _cacheRepository.FetchByIdAsync(Id, ct);

            if (fetchModel == null)
            {
                fetchModel = await _repository.FetchByIdAsync(Id, ct);
            }

            TEditableVM model = _mapper.Map<TEntity, TEditableVM>(fetchModel);
            result.Set(StatusCode.Succeeded, model);
        });

        return result;
    }

    public override async Task<IResponse<bool>> Edit(TKey Id, TEditableVM Model, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Edit, _logger);

        await result.FillAsync(() => RepositoryMutationPolicy.ExecuteWriteAsync(_repository, async token =>
        {
            var editedModel = _mapper.Map<TEditableVM, TEntity>(Model);
            var data = await _repository.UpdateAsync(Id, editedModel, token);

            await _cacheRepository.UpdateAsync(Id, editedModel, token);

            result.Set(data ? StatusCode.Succeeded : StatusCode.Failed, data);
        }, ct));

        return result;
    }

    public override async Task<IResponse<bool>> Delete(TKey Id, CancellationToken ct = default)
    {
        IResponse<bool> result = new Response<bool>(ServiceName, OperationType.Delete, _logger);
        await result.FillAsync(() => DeleteWithinPolicyAsync(Id, result, ct,
            token => InvalidateCacheAsync(Id, token)));
        return result;
    }

    private async Task InvalidateCacheAsync(TKey id, CancellationToken ct)
    {
        try
        {
            await _cacheRepository.DeleteAsync(id, ct);
        }
        catch (KeyNotFoundException)
        {
            // A missing entry is already invalidated. Other cache failures must abort
            // before the authoritative record is deleted.
        }
    }
}


using AutoMapper;
using AutoMapper.QueryableExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.Contract.IModel;
using Sardanapal.Ef.Repository;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.Attributes;
using Sardanapal.Localization;
using Sardanapal.Ef.Helper;
using Sardanapal.Share.Helpers;
using Sardanapal.ViewModel.Models;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service;

public abstract class EFPanelServiceBase<TEFDatabaseManager, TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    : EFCrudServiceBase<TEFDatabaseManager, TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>
    , IPanelService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
    where TEFDatabaseManager : IEFDatabaseManager
    where TRepository : IEFCrudRepository<TKey, TEntity>
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TEntity : class, IBaseEntityModel<TKey>, new()
    where TSearchVM : class, new()
    where TVM : class, new()
    where TNewVM : class, new()
    where TEditableVM : class, new()
{
    protected EFPanelServiceBase(TEFDatabaseManager dbManager, TRepository repository, IMapper mapper, ILogger logger)
    : base(dbManager, repository, mapper, logger)
    {

    }

    public virtual async Task<IResponse<GridVM<TKey, SelectOptionVM<TKey, object>>>>
        GetDictionary(GridSearchModelVM<TKey, TSearchVM> searchModel = null, CancellationToken ct = default)
    {
        IResponse<GridVM<TKey, SelectOptionVM<TKey, object>>> result
            = new Response<GridVM<TKey, SelectOptionVM<TKey, object>>>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            if (searchModel is null)
                searchModel = new();
            if (searchModel.Fields is null)
                searchModel.Fields = new();

            var data = new GridVM<TKey, SelectOptionVM<TKey, object>>(searchModel);

            var entities = await _repository.FetchAllAsync(ct);
            entities = entities.ApplyFilters(searchModel);
            entities = Search(entities, searchModel.Fields);

            data.SearchModel.TotalCount = await entities.CountAsync(ct);

            var list = await QueryHelper.Search(entities, searchModel)
                .ProjectTo<SelectOptionVM<TKey, object>>(_mapper.ConfigurationProvider)
                .ToListAsync(ct);

            data.List = list;

            result.Set(StatusCode.Succeeded, data);
        });

        return result;
    }

    public virtual async Task<IResponse<string>> ResolveTitle(TKey id, CancellationToken ct = default)
    {
        IResponse<string> result = new Response<string>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            TEntity entity = await _repository.FetchByIdAsync(id, ct);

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

    public virtual async Task<IResponse<byte[]>> GetExcel<T>(GridSearchModelVM<TKey, TSearchVM> searchModel = null, CancellationToken ct = default)
        where T : class
    {
        IResponse<byte[]> result = new Response<byte[]>(ServiceName, OperationType.Fetch, _logger);

        await result.FillAsync(async () =>
        {
            GridSearchModelVM<TKey, TSearchVM> exportModel = searchModel is null
                ? new GridSearchModelVM<TKey, TSearchVM>()
                : searchModel with { PageSize = 0, PageIndex = 0 };

            IResponse<GridVM<TKey, T>> grid = await GetAll<T>(exportModel, ct);

            if (!grid.IsSuccess)
            {
                result.Set(grid.StatusCode, grid.DeveloperMessages ?? [], grid.UserMessage);
                return;
            }

            byte[] excel = ExcelHelper.ToExcel(grid.Data?.List, exportModel.Columns);

            result.Set(StatusCode.Succeeded, excel);
        });

        return result;
    }
}

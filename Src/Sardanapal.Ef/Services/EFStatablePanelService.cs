using AutoMapper;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.StateMachine;
using Sardanapal.Ef.Repository;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service
{
    public abstract class EFStatablePanelServiceBase<TEFDatabaseManager, TRepository, TKey, TEntity, TState, TSearchVM, TVM, TNewVM, TEditableVM>
        : EFPanelServiceBase<TEFDatabaseManager, TRepository, TKey, TEntity, TSearchVM, TVM, TNewVM, TEditableVM>,
          IStatablePanelService<TKey, TEntity, TState, TSearchVM, TVM, TNewVM, TEditableVM>
        where TEFDatabaseManager : IEFDatabaseManager
        where TRepository : IEFCrudRepository<TKey, TEntity>
        where TKey : IComparable<TKey>, IEquatable<TKey>
        where TEntity : class, IBaseEntityModel<TKey>, IStatableEntity<TState>, new()
        where TState : struct, Enum
        where TSearchVM : class, new()
        where TVM : class, new()
        where TNewVM : class, new()
        where TEditableVM : class, new()
    {
        private readonly EFStatableServiceOperations<TKey, TEntity, TState> _statable;

        protected EFStatablePanelServiceBase(TEFDatabaseManager dbManager, TRepository repository, IMapper mapper,
            ILogger logger, IStateMachineHandler<TEntity, TState> stateMachine)
            : base(dbManager, repository, mapper, logger)
        {
            _statable = new(dbManager, repository, mapper, logger, stateMachine);
        }

        public override Task<IResponse<TKey>> Add(TNewVM model, CancellationToken ct = default)
        {
            return _statable.AddAsync(ServiceName, model, null, FillEntityKey, ct);
        }

        public virtual Task<IResponse<TKey>> Add(TNewVM model, TState initialState, CancellationToken ct)
        {
            return _statable.AddAsync(ServiceName, model, initialState, FillEntityKey, ct);
        }

        protected override ValueTask<bool> CanEditEntityAsync(TEntity entity, CancellationToken ct)
        {
            return _statable.CanEditAsync(entity, ct);
        }

        public virtual Task<IResponse<bool>> ChangeState(TKey id, TState state, CancellationToken ct = default)
        {
            return _statable.ChangeStateAsync(ServiceName, id, state, ct);
        }

        protected override ValueTask<bool> CanDeleteEntityAsync(TEntity entity, CancellationToken ct)
        {
            return _statable.CanDeleteAsync(entity, ct);
        }

        protected override Task<bool> IsEditStateUnchangedAsync(TEditableVM model, TEntity entity, CancellationToken ct)
        {
            return _statable.IsEditStateUnchangedAsync(model, entity, ct);
        }

        protected override void MapEditableEntity(TEditableVM model, TEntity entity)
        {
            _statable.MapEdit(model, entity);
        }
    }
}

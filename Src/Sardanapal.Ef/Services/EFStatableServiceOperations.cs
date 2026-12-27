using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.StateMachine;
using Sardanapal.Ef.Repository;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.Localization;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service
{
    internal sealed class EFStatableServiceOperations<TKey, TEntity, TState>(
        IEFDatabaseManager databaseManager, IEFCrudRepository<TKey, TEntity> repository, IMapper mapper,
        ILogger logger, IStateMachineHandler<TEntity, TState> stateMachine)
        where TKey : IComparable<TKey>, IEquatable<TKey>
        where TEntity : class, IBaseEntityModel<TKey>, IStatableEntity<TState>, new()
        where TState : struct, Enum
    {
        private readonly IStateMachineHandler<TEntity, TState> _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));

        internal async Task<IResponse<TKey>> AddAsync<TNewVM>(
            string serviceName, TNewVM model, TState? initialState, Func<TEntity, Task> fillEntityKey, CancellationToken ct)
        {
            IResponse<TKey> response = new Response<TKey>(serviceName, OperationType.Add, logger);
            InitialStateSelectionRequiredException<TState>? missingSelection = null;

            await response.FillAsync(async () =>
            {
                await using IDbContextTransaction? transaction = databaseManager.HasActiveTransaction
                    ? null
                    : await databaseManager.CreatTransactionAsync(ct);

                TEntity entity = mapper.Map<TNewVM, TEntity>(model);
                if (entity.State.HasValue)
                {
                    entity.State = null;
                }

                await fillEntityKey(entity);
                TransitionResult<TState> initialized = await _stateMachine.InitializeAsync(entity, initialState, ct);
                if (initialized.Status == TransitionStatus.InitialStateSelectionRequired)
                {
                    missingSelection = new(initialized.EligibleInitialStates);
                    return;
                }

                if (initialized.Status != TransitionStatus.Applied)
                {
                    string message = $"The entity could not be initialized ({initialized.Status}).";
                    response.Set(StatusCode.Failed, [], message);
                    return;
                }

                await repository.AddAsync(entity, ct);
                await databaseManager.SaveChangesAsync(ct);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(ct);
                }

                response.Set(StatusCode.Succeeded, entity.Id);
            });

            if (missingSelection is not null)
            {
                throw missingSelection;
            }

            return response;
        }

        internal ValueTask<bool> CanEditAsync(TEntity entity, CancellationToken ct)
        {
            return _stateMachine.CanEditAsync(entity, ct);
        }

        internal ValueTask<bool> CanDeleteAsync(TEntity entity, CancellationToken ct)
        {
            return _stateMachine.CanDeleteAsync(entity, ct);
        }

        internal async Task<IResponse<bool>> ChangeStateAsync(string serviceName, TKey id, TState state, CancellationToken ct)
        {
            IResponse<bool> response = new Response<bool>(serviceName, OperationType.Edit, logger);
            await response.FillAsync(async () =>
            {
                await using IDbContextTransaction? transaction = databaseManager.HasActiveTransaction
                    ? null
                    : await databaseManager.CreatTransactionAsync(ct);

                TEntity entity = await repository.FetchByIdAsync(id, ct);
                if (entity is null)
                {
                    response.Set(StatusCode.NotExists, [], Messages.NotExist);
                    return;
                }

                TransitionResult<TState> transition = await _stateMachine.TransitionAsync(entity, state, ct);
                if (transition.Status != TransitionStatus.Applied)
                {
                    response.Set(StatusCode.Forbidden, [$"{transition.Status}"], "The requested state transition is not allowed.");
                    return;
                }

                await databaseManager.SaveChangesAsync(ct);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(ct);
                }

                response.Set(StatusCode.Succeeded, true);
            });
            return response;
        }

        internal async Task<bool> IsEditStateUnchangedAsync<TEditableVM>(TEditableVM model, TEntity entity, CancellationToken ct)
        {
            // Validate on a detached instance first: a rejected edit must not leave
            // changes to the tracked aggregate that can later be saved by the caller.
            TEntity preview = await repository.FetchAll(ct).AsNoTracking()
                .FirstAsync(candidate => candidate.Id.Equals(entity.Id), ct);
            TState? state = entity.State;
            if (!EqualityComparer<TState?>.Default.Equals(preview.State, state))
            {
                preview.State = state;
            }
            mapper.Map(model, preview);
            return EqualityComparer<TState?>.Default.Equals(preview.State, state);
        }

        internal void MapEdit<TEditableVM>(TEditableVM model, TEntity entity)
        {
            TState? state = entity.State;
            try
            {
                mapper.Map(model, entity);
                if (!EqualityComparer<TState?>.Default.Equals(entity.State, state))
                {
                    throw new InvalidOperationException("State cannot be changed through Edit. Use ChangeState.");
                }
            }
            finally
            {
                if (!EqualityComparer<TState?>.Default.Equals(entity.State, state))
                {
                    entity.State = state;
                }
            }
        }
    }
}

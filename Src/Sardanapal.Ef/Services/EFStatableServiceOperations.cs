using AutoMapper;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IService;
using Sardanapal.Domain.StateMachine;
using Sardanapal.Ef.Repository;
using Sardanapal.Ef.UnitOfWork;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service
{
    internal sealed class EFStatableServiceOperations<TKey, TEntity, TState>(
        IEFDatabaseManager databaseManager, IEFCrudRepository<TKey, TEntity> repository, IMapper mapper,
        ILogger logger, StateMachineHandlerBase<TEntity, TState> stateMachine)
        where TKey : IComparable<TKey>, IEquatable<TKey>
        where TEntity : class, IBaseEntityModel<TKey>, IStatableEntity<TState>, new()
        where TState : struct, Enum
    {
        private readonly StateMachineHandlerBase<TEntity, TState> _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));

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

        internal void MapEdit<TEditableVM>(TEditableVM model, TEntity entity)
        {
            TState? state = entity.State;
            try
            {
                mapper.Map(model, entity);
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

namespace Sardanapal.Domain.StateMachine;

/// <summary>Queries and applies entity state changes within the caller's persistence boundary.</summary>
public interface IStateMachineHandler<TEntity, TState>
    where TEntity : class
    where TState : struct, Enum
{
    event StateTransitionEventHandler<TEntity, TState>? BeforeTransition;
    event StateTransitionEventHandler<TEntity, TState>? AfterTransition;

    ValueTask<bool> CanEditAsync(TEntity entity, CancellationToken cancellationToken = default);

    ValueTask<bool> CanDeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<TState>> GetAvailableInitialStatesAsync(
        TEntity entity, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<TState>> GetAvailableStatesAsync(
        TEntity entity, CancellationToken cancellationToken = default);

    ValueTask<TransitionResult<TState>> InitializeAsync(
        TEntity entity, TState? requestedState = null, CancellationToken cancellationToken = default);

    ValueTask<TransitionResult<TState>> TransitionAsync(
        TEntity entity, TState destination, CancellationToken cancellationToken = default);
}

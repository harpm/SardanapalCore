namespace Sardanapal.Domain.StateMachine
{
    public sealed record InitialState<TEntity, TState>(
        TState State,
        Func<TEntity, CancellationToken, ValueTask<bool>>? Guard = null)
        where TEntity : class
        where TState : struct, Enum;

    public sealed record StateTransition<TEntity, TState>(
        TState From,
        TState To,
        Func<TEntity, CancellationToken, ValueTask<bool>>? Guard = null)
        where TEntity : class
        where TState : struct, Enum;

    public sealed record TransitionContext<TEntity, TState>(TEntity Entity, TState? From, TState To)
        where TEntity : class
        where TState : struct, Enum;

    public delegate ValueTask StateTransitionEventHandler<TEntity, TState>(
        TransitionContext<TEntity, TState> context, CancellationToken cancellationToken)
        where TEntity : class
        where TState : struct, Enum;

    public enum TransitionStatus
    {
        Applied,
        AlreadyInitialized,
        NotInitialized,
        NoEligibleInitialState,
        InitialStateSelectionRequired,
        InitialStateNotEligible,
        TransitionNotDefined,
        GuardRejected
    }

    public sealed class TransitionResult<TState> where TState : struct, Enum
    {
        internal TransitionResult(TransitionStatus status, TState? state, IReadOnlyList<TState>? eligibleInitialStates = null)
        {
            Status = status;
            State = state;
            EligibleInitialStates = eligibleInitialStates ?? [];
        }

        public TransitionStatus Status { get; }
        public TState? State { get; }
        public IReadOnlyList<TState> EligibleInitialStates { get; }
    }
}

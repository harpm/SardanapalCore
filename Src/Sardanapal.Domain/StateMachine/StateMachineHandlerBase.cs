namespace Sardanapal.Domain.StateMachine
{
    /// <summary>Evaluates and applies entity state changes. The caller owns persistence and the transaction.</summary>
    /// <remarks>
    /// Guards can also run during read-only availability queries and must be free of side effects.
    /// Execute each state change and its hooks inside the caller's transaction. On a failure after mutation,
    /// roll back the transaction and reload or discard the entity instance before reusing it.
    /// The caller serializes access to the entity instance and handles persistence concurrency.
    /// </remarks>
    public abstract class StateMachineHandlerBase<TEntity, TState> : IStateMachineHandler<TEntity, TState>
        where TEntity : class
        where TState : struct, Enum
    {
        private readonly Dictionary<TState, Dictionary<TState, StateTransition<TEntity, TState>>> _transitions;

        /// <summary>Runs after the before hook and before assigning the state.</summary>
        public event StateTransitionEventHandler<TEntity, TState>? BeforeTransition;

        /// <summary>Runs after the after hook and before the caller saves and commits.</summary>
        public event StateTransitionEventHandler<TEntity, TState>? AfterTransition;

        protected StateMachineHandlerBase(IEnumerable<StateTransition<TEntity, TState>> transitions)
        {
            ArgumentNullException.ThrowIfNull(transitions);
            _transitions = transitions.GroupBy(transition => transition.From).ToDictionary(
                group => group.Key,
                group => group.ToDictionary(transition => transition.To));
        }

        protected abstract TState? GetState(TEntity entity);

        protected abstract IEnumerable<InitialState<TEntity, TState>> GetInitialStates(TEntity entity);

        protected abstract void SetState(TEntity entity, TState state);

        /// <summary>Returns whether CRUD edits are allowed for this entity. Workflows must opt in.</summary>
        public virtual ValueTask<bool> CanEditAsync(TEntity entity, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(false);
        }

        /// <summary>Runs before the in-memory change, within the caller's transaction.
        /// Be careful to put base.BeforeTransitionAsync() in your override to raise subscribed events.
        /// </summary>
        protected virtual async ValueTask BeforeTransitionAsync(TransitionContext<TEntity, TState> context, CancellationToken cancellationToken)
        {
            await NotifyAsync(BeforeTransition, context, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Runs after the in-memory change, within the caller's transaction and before commit.
        /// Be careful to put base.AfterTransitionAsync() in your override to raise subscribed events.
        /// </summary>
        protected virtual async ValueTask AfterTransitionAsync(TransitionContext<TEntity, TState> context, CancellationToken cancellationToken)
        {
            await NotifyAsync(AfterTransition, context, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask<IReadOnlyList<TState>> GetAvailableInitialStatesAsync(
            TEntity entity, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            cancellationToken.ThrowIfCancellationRequested();
            if (GetState(entity).HasValue)
            {
                return [];
            }

            List<TState> available = [];
            foreach (InitialState<TEntity, TState> candidate in GetInitialStates(entity))
            {
                if (await PassesGuardAsync(candidate.Guard, entity, cancellationToken).ConfigureAwait(false))
                {
                    available.Add(candidate.State);
                }
            }

            return available.Distinct().ToArray();
        }

        public async ValueTask<IReadOnlyList<TState>> GetAvailableStatesAsync(
            TEntity entity, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            cancellationToken.ThrowIfCancellationRequested();
            if (GetState(entity) is not TState state || !_transitions.TryGetValue(state, out Dictionary<TState, StateTransition<TEntity, TState>>? transitions))
            {
                return [];
            }

            List<TState> available = [];
            foreach (StateTransition<TEntity, TState> transition in transitions.Values)
            {
                if (await PassesGuardAsync(transition.Guard, entity, cancellationToken).ConfigureAwait(false))
                {
                    available.Add(transition.To);
                }
            }

            return available.ToArray();
        }

        public async ValueTask<TransitionResult<TState>> InitializeAsync(
            TEntity entity, TState? requestedState = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            cancellationToken.ThrowIfCancellationRequested();
            if (GetState(entity) is TState current)
            {
                return new(TransitionStatus.AlreadyInitialized, current);
            }

            IReadOnlyList<TState> available = await GetAvailableInitialStatesAsync(entity, cancellationToken).ConfigureAwait(false);
            if (available.Count == 0)
            {
                return new(TransitionStatus.NoEligibleInitialState, null);
            }

            if (requestedState is TState selection && !available.Contains(selection))
            {
                return new(TransitionStatus.InitialStateNotEligible, null, available);
            }

            if (requestedState is null && available.Count > 1)
            {
                return new(TransitionStatus.InitialStateSelectionRequired, null, available);
            }

            return await ApplyAsync(new(entity, null, requestedState ?? available[0]), cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask<TransitionResult<TState>> TransitionAsync(
            TEntity entity, TState destination, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            cancellationToken.ThrowIfCancellationRequested();
            if (GetState(entity) is not TState state)
            {
                return new(TransitionStatus.NotInitialized, null);
            }

            if (!_transitions.TryGetValue(state, out Dictionary<TState, StateTransition<TEntity, TState>>? transitions) ||
                !transitions.TryGetValue(destination, out StateTransition<TEntity, TState>? transition))
            {
                return new(TransitionStatus.TransitionNotDefined, state);
            }

            if (!await PassesGuardAsync(transition.Guard, entity, cancellationToken).ConfigureAwait(false))
            {
                return new(TransitionStatus.GuardRejected, state);
            }

            return await ApplyAsync(new(entity, state, destination), cancellationToken).ConfigureAwait(false);
        }

        private static async ValueTask<bool> PassesGuardAsync(
            Func<TEntity, CancellationToken, ValueTask<bool>>? guard, TEntity entity, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool allowed = guard is null || await guard(entity, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return allowed;
        }

        private async ValueTask<TransitionResult<TState>> ApplyAsync(
            TransitionContext<TEntity, TState> context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await BeforeTransitionAsync(context, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            SetState(context.Entity, context.To);
            await AfterTransitionAsync(context, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new(TransitionStatus.Applied, context.To);
        }

        private static async ValueTask NotifyAsync(StateTransitionEventHandler<TEntity, TState>? subscribers,
            TransitionContext<TEntity, TState> context, CancellationToken cancellationToken)
        {
            if (subscribers is null)
            {
                return;
            }

            foreach (StateTransitionEventHandler<TEntity, TState> subscriber in subscribers.GetInvocationList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await subscriber(context, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

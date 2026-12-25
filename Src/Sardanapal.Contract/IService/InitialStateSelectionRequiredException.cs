namespace Sardanapal.Contract.IService
{
    public sealed class InitialStateSelectionRequiredException<TState> : InvalidOperationException
        where TState : struct, Enum
    {
        public InitialStateSelectionRequiredException(IReadOnlyList<TState> availableStates)
            : base("Several initial states are available. Choose an initial state before creating the entity.")
        {
            AvailableStates = Array.AsReadOnly(availableStates.ToArray());
        }

        public IReadOnlyList<TState> AvailableStates { get; }
    }
}

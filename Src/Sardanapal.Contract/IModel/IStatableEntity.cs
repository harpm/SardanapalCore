namespace Sardanapal.Contract.IModel
{
    public interface IStatableEntity<TState> where TState : struct, Enum
    {
        TState? State { get; set; }
    }
}

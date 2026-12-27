using Sardanapal.Contract.IModel;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Contract.IService
{
    public interface IStatableCrudService<TKey, TEntity, TState, TSearchVM, TVM, TNewVM, TEditableVM>
        : ICrudService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
        where TKey : IEquatable<TKey>, IComparable<TKey>
        where TEntity : IStatableEntity<TState>
        where TState : struct, Enum
        where TSearchVM : class, new()
        where TVM : class, new()
        where TNewVM : class, new()
        where TEditableVM : class, new()
    {
        Task<IResponse<TKey>> Add(TNewVM model, TState initialState, CancellationToken ct);

        Task<IResponse<bool>> ChangeState(TKey id, TState state, CancellationToken ct = default);
    }
}

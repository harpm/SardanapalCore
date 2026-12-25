using Sardanapal.Contract.IModel;

namespace Sardanapal.Contract.IService
{
    public interface IStatablePanelService<TKey, TEntity, TState, TSearchVM, TVM, TNewVM, TEditableVM>
        : IStatableCrudService<TKey, TEntity, TState, TSearchVM, TVM, TNewVM, TEditableVM>,
          IPanelService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>
        where TKey : IEquatable<TKey>, IComparable<TKey>
        where TEntity : IStatableEntity<TState>
        where TState : struct, Enum
        where TSearchVM : class, new()
        where TVM : class, new()
        where TNewVM : class, new()
        where TEditableVM : class, new()
    {
    }
}

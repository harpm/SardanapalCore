
using Sardanapal.Share.Filters;

namespace Sardanapal.ViewModel.Models;

public interface IGridSearchVM
{
    string? DynamicField { get; set; }
    string? SortId { get; set; }
    bool SortAscending { get; set; }
    int PageIndex { get; set; }
    int PageSize { get; set; }
    int TotalCount { get; set; }
    string[]? Columns { get; set; }
}

public abstract record GridSearchModelVM<TKey> : IGridSearchVM
    where TKey : IComparable<TKey>, IEquatable<TKey>
{
    public virtual string? DynamicField { get; set; }
    public virtual string? SortId { get; set; }
    public virtual bool SortAscending { get; set; } = true;
    public virtual int PageIndex { get; set; }
    public virtual int PageSize { get; set; } = 25;
    public virtual int TotalCount { get; set; }
    public virtual string[]? Columns { get; set; }
    public virtual FilterGroupVM? Filter { get; set; }
    public virtual TKey LastIdentifier { get; set; }
}

public record GridSearchModelVM<TKey, TSearchVM> : GridSearchModelVM<TKey>
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TSearchVM : class
{
    public TSearchVM? Fields { get; set; }
}

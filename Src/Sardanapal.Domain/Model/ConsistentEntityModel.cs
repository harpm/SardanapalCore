using Sardanapal.Contract.IModel;

namespace Sardanapal.Domain.Model;

public abstract class ConsistentEntityModelBase<TKey> : BaseEntityModel<TKey>, IConsistentEntityModelBase
    where TKey : IComparable<TKey>, IEquatable<TKey>
{
    public virtual long Version { get; set; }
}

public abstract class ConsistentEntityModel<TKey, TUserKey> : EntityModel<TKey, TUserKey>, IConsistentEntityModelBase
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TUserKey : IComparable<TUserKey>, IEquatable<TUserKey>
{
    public virtual long Version { get; set; }
}

public abstract class ConsistentLogical<TKey> : LogicalBaseEntityModel<TKey>, IConsistentEntityModelBase
    where TKey : IComparable<TKey>, IEquatable<TKey>
{
    public virtual long Version { get; set; }
}

public abstract class ConsistentLogicalEntityModel<TKey, TUserKey> : LogicalEntityModel<TKey, TUserKey>, IConsistentEntityModelBase
    where TKey : IComparable<TKey>, IEquatable<TKey>
    where TUserKey : IComparable<TUserKey>, IEquatable<TUserKey>
{
    public virtual long Version { get; set; }
}

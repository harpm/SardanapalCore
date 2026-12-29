namespace Sardanapal.Contract.IModel;

public interface IConsistentEntityModelBase : IDomainModel
{
    long Version { get; set; }
}

namespace Sardanapal.Ef.UnitOfWork
{
    /// <summary>A database transaction or savepoint and its corresponding tracked changes.</summary>
    public interface IEFMutationScope : IAsyncDisposable
    {
        Task CommitAsync(CancellationToken ct = default);
    }
}

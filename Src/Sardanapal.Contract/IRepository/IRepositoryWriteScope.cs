namespace Sardanapal.Contract.IRepository
{
    /// <summary>
    /// A repository's provider-owned concurrency boundary for read/check/write operations.
    /// </summary>
    /// <remarks>
    /// The callback may read and mutate the repository. Implementations must serialize conflicting
    /// writes (including policy-relevant dependent writes) or reject conflicts before committing;
    /// every relevant writer must participate. Nested repository calls made by the callback must
    /// use the same boundary. Do not start parallel or unawaited work inside the callback.
    /// </remarks>
    public interface IRepositoryWriteScope
    {
        Task ExecuteWriteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default);
    }
}

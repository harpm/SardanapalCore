using Microsoft.EntityFrameworkCore.Storage;

namespace Sardanapal.Ef.UnitOfWork
{
    internal sealed class EFMutationScope(IDbContextTransaction transaction, bool ownsTransaction,
        string? savepoint, EFTrackedChanges trackedChanges) : IEFMutationScope
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken ct = default)
        {
            if (ownsTransaction)
            {
                await transaction.CommitAsync(ct);
            }
            else
            {
                await transaction.ReleaseSavepointAsync(savepoint!, ct);
            }

            trackedChanges.Accept();
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_committed)
                {
                    // Cleanup must run even when the caller's operation was canceled.
                    if (ownsTransaction)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                    else
                    {
                        await transaction.RollbackToSavepointAsync(savepoint!, CancellationToken.None);
                        await transaction.ReleaseSavepointAsync(savepoint!, CancellationToken.None);
                    }
                }
            }
            finally
            {
                try
                {
                    trackedChanges.Dispose();
                }
                finally
                {
                    if (ownsTransaction)
                    {
                        await transaction.DisposeAsync();
                    }
                }
            }
        }
    }
}

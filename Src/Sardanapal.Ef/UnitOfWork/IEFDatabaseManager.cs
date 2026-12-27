// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Sardanapal.Ef.UnitOfWork;

public interface IEFDatabaseManager
{
    bool HasActiveTransaction => false;
    IDbContextTransaction CreatTransaction();
    Task<IDbContextTransaction> CreatTransactionAsync(CancellationToken ct = default);
    /// <summary>Starts a rollback-safe mutation with change tracker restoration.</summary>
    Task<IEFMutationScope> BeginMutationAsync(IsolationLevel? isolationLevel = null, CancellationToken ct = default)
    {
        throw new NotSupportedException("This database manager does not support rollback-safe mutations.");
    }

    EFTrackedChanges CaptureTrackedChanges()
    {
        throw new NotSupportedException("This database manager does not support change tracker checkpoints.");
    }

    int SaveChanges();
    Task<int> SaveChangesAsync(CancellationToken ct = default);

}

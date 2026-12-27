// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Sardanapal.Ef.UnitOfWork;

public interface IEFDatabaseManager
{
    bool HasActiveTransaction => false;
    IDbContextTransaction CreatTransaction();
    Task<IDbContextTransaction> CreatTransactionAsync(CancellationToken ct = default);
    /// <summary>Isolation of an existing caller transaction, if known.</summary>
    IsolationLevel? CurrentTransactionIsolationLevel => null;

    Task<IDbContextTransaction> CreatTransactionAsync(IsolationLevel isolationLevel, CancellationToken ct)
    {
        throw new NotSupportedException("This database manager does not support selecting transaction isolation.");
    }

    int SaveChanges();
    Task<int> SaveChangesAsync(CancellationToken ct = default);

}

// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;

namespace Sardanapal.Ef.UnitOfWork;

public interface IEFDatabaseManager
{
    bool HasActiveTransaction => false;
    IDbContextTransaction CreatTransaction();
    Task<IDbContextTransaction> CreatTransactionAsync(CancellationToken ct = default);
    int SaveChanges();
    Task<int> SaveChangesAsync(CancellationToken ct = default);

}

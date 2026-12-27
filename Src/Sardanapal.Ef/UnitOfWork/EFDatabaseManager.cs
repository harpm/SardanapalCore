// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Sardanapal.Ef.UnitOfWork;

public class EFDatabaseManager<TUnitOfWork> : IEFDatabaseManager
    where TUnitOfWork : DbContext, ISdUnitOfWork
{
    protected TUnitOfWork _context;
    public EFDatabaseManager(TUnitOfWork dbContext)
    {
        _context = dbContext;
    }

    public bool HasActiveTransaction => _context.Database.CurrentTransaction is not null;

    public virtual IDbContextTransaction CreatTransaction()
    {
        return _context.Database.BeginTransaction();
    }

    public virtual Task<IDbContextTransaction> CreatTransactionAsync(CancellationToken ct = default)
    {
        return _context.Database.BeginTransactionAsync(ct);
    }

    public virtual async Task<IEFMutationScope> BeginMutationAsync(IsolationLevel? isolationLevel = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EFTrackedChanges checkpoint = new(_context);
        IDbContextTransaction? existing = _context.Database.CurrentTransaction;
        if (existing is not null)
        {
            if (!existing.SupportsSavepoints)
            {
                throw new NotSupportedException("The active transaction must support savepoints for rollback-safe mutations.");
            }

            if (isolationLevel.HasValue && existing.GetDbTransaction().IsolationLevel != isolationLevel.Value)
            {
                throw new InvalidOperationException($"The active transaction must use {isolationLevel.Value} isolation.");
            }

            string savepoint = $"sd_{Guid.NewGuid():N}";
            await existing.CreateSavepointAsync(savepoint, ct);
            return new EFMutationScope(existing, false, savepoint, checkpoint);
        }

        IDbContextTransaction transaction = isolationLevel.HasValue
            ? await _context.Database.BeginTransactionAsync(isolationLevel.Value, ct)
            : await CreatTransactionAsync(ct);
        return new EFMutationScope(transaction, true, null, checkpoint);
    }

    public virtual EFTrackedChanges CaptureTrackedChanges()
    {
        return new EFTrackedChanges(_context);
    }

    public virtual int SaveChanges()
    {
        return _context.SaveChanges();
    }

    public virtual Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        return _context.SaveChangesAsync(ct);
    }
}

// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IRepository;
using Sardanapal.Localization;

namespace Sardanapal.Service.Repository
{
    public abstract class MemoryRepositoryBase<TKey, TModel> : IMemoryRepository<TKey, TModel>, IRepositoryWriteScope
        where TKey : IComparable<TKey>, IEquatable<TKey>
        where TModel : class, IBaseEntityModel<TKey>, new()
    {
        private sealed class WriteGate
        {
            internal readonly SemaphoreSlim Semaphore = new(1, 1);
            internal readonly AsyncLocal<bool> IsHeld = new();
        }

        private static readonly ConditionalWeakTable<ConcurrentDictionary<TKey, TModel>, WriteGate> _gates = new();

        protected virtual ConcurrentDictionary<TKey, TModel> _db { get; set; }
            = new ConcurrentDictionary<TKey, TModel>();

        protected virtual ConcurrentDictionary<TKey, TModel> GetInternalDB()
        {
            return _db;
        }

        private WriteGate GetWriteGate()
        {
            return _gates.GetValue(GetInternalDB(), _ => new WriteGate());
        }

        public virtual async Task ExecuteWriteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(operation);
            ct.ThrowIfCancellationRequested();
            WriteGate gate = GetWriteGate();
            if (gate.IsHeld.Value)
            {
                await operation(ct);
                return;
            }

            await gate.Semaphore.WaitAsync(ct);
            gate.IsHeld.Value = true;
            try
            {
                await operation(ct);
            }
            finally
            {
                gate.IsHeld.Value = false;
                gate.Semaphore.Release();
            }
        }

        private TResult ExecuteWrite<TResult>(Func<TResult> operation, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            WriteGate gate = GetWriteGate();
            if (gate.IsHeld.Value)
            {
                return operation();
            }

            gate.Semaphore.Wait(ct);
            gate.IsHeld.Value = true;
            try
            {
                return operation();
            }
            finally
            {
                gate.IsHeld.Value = false;
                gate.Semaphore.Release();
            }
        }

        public virtual void Add(TModel model, CancellationToken ct = default)
        {
            ExecuteWrite(() => GetInternalDB().TryAdd(model.Id, model), ct);
        }

        public virtual Task AddAsync(TModel model, CancellationToken ct = default)
        {
            return ExecuteWriteAsync(token =>
            {
                GetInternalDB().TryAdd(model.Id, model);
                return Task.CompletedTask;
            }, ct);
        }

        public virtual IEnumerable<TModel> FetchAll(CancellationToken ct = default)
        {
            return GetInternalDB().Select(kvp => kvp.Value).AsEnumerable();
        }

        public virtual Task<IEnumerable<TModel>> FetchAllAsync(CancellationToken ct = default)
        {
            return Task.FromResult(GetInternalDB().Select(kvp => kvp.Value).ToList().AsEnumerable());
        }

        public virtual TModel FetchById(TKey id, CancellationToken ct = default)
        {
            return GetInternalDB().TryGetValue(id, out TModel model) ? model : default;
        }

        public virtual Task<TModel> FetchByIdAsync(TKey id, CancellationToken ct = default)
        {
            return Task.FromResult(GetInternalDB().TryGetValue(id, out TModel model) ? model : default);
        }

        public virtual bool Update(TKey key, TModel model, CancellationToken ct = default)
        {
            return ExecuteWrite(() =>
            {
                ConcurrentDictionary<TKey, TModel> db = GetInternalDB();
                return db.TryGetValue(key, out TModel oldModel) && db.TryUpdate(key, model, oldModel);
            }, ct);
        }

        public virtual async Task<bool> UpdateAsync(TKey key, TModel model, CancellationToken ct = default)
        {
            bool updated = false;
            await ExecuteWriteAsync(token =>
            {
                ConcurrentDictionary<TKey, TModel> db = GetInternalDB();
                updated = db.TryGetValue(key, out TModel oldModel) && db.TryUpdate(key, model, oldModel);
                return Task.CompletedTask;
            }, ct);
            return updated;
        }

        public virtual void Delete(TKey key, CancellationToken ct = default)
        {
            ExecuteWrite(() =>
            {
                if (!GetInternalDB().TryRemove(key, out TModel _))
                {
                    throw new KeyNotFoundException(ResourceHelper.CreateNotFoundByKeyMessage(key));
                }
                return true;
            }, ct);
        }

        public virtual Task DeleteAsync(TKey key, CancellationToken ct = default)
        {
            return ExecuteWriteAsync(token =>
            {
                if (!GetInternalDB().TryRemove(key, out TModel _))
                {
                    throw new KeyNotFoundException(ResourceHelper.CreateNotFoundByKeyMessage(key));
                }
                return Task.CompletedTask;
            }, ct);
        }

        public virtual void DeleteRange(IEnumerable<TKey> keys, CancellationToken ct = default)
        {
            ExecuteWrite(() =>
            {
                foreach (TKey key in keys)
                {
                    GetInternalDB().TryRemove(key, out _);
                }
                return true;
            }, ct);
        }

        public virtual Task DeleteRangeAsync(IEnumerable<TKey> keys, CancellationToken ct = default)
        {
            return ExecuteWriteAsync(token =>
            {
                foreach (TKey key in keys)
                {
                    GetInternalDB().TryRemove(key, out _);
                }
                return Task.CompletedTask;
            }, ct);
        }
    }
}

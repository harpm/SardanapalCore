// Licensed under the MIT license.

using System.Collections.Concurrent;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IRepository;
using Sardanapal.Localization;

namespace Sardanapal.Service.Repository
{
    public abstract class MemoryRepositoryBase<TKey, TModel> : IMemoryRepository<TKey, TModel>
        where TKey : IComparable<TKey>, IEquatable<TKey>
        where TModel : class, IBaseEntityModel<TKey>, new()
    {
        protected virtual ConcurrentDictionary<TKey, TModel> _db { get; set; }
            = new ConcurrentDictionary<TKey, TModel>();

        protected virtual ConcurrentDictionary<TKey, TModel> GetInternalDB()
        {
            return _db;
        }

        public virtual void Add(TModel model, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            GetInternalDB().TryAdd(model.Id, model);
        }

        public virtual Task AddAsync(TModel model, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            GetInternalDB().TryAdd(model.Id, model);
            return Task.CompletedTask;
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
            ct.ThrowIfCancellationRequested();
            var db = GetInternalDB();
            return db.TryGetValue(key, out TModel oldModel) && db.TryUpdate(key, model, oldModel);
        }

        public virtual Task<bool> UpdateAsync(TKey key, TModel model, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var db = GetInternalDB();
            return Task.FromResult(db.TryGetValue(key, out TModel oldModel) && db.TryUpdate(key, model, oldModel));
        }

        public virtual void Delete(TKey key, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!GetInternalDB().TryRemove(key, out _))
                throw new KeyNotFoundException(ResourceHelper.CreateNotFoundByKeyMessage(key));
        }

        public virtual Task DeleteAsync(TKey key, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!GetInternalDB().TryRemove(key, out _))
                throw new KeyNotFoundException(ResourceHelper.CreateNotFoundByKeyMessage(key));
            return Task.CompletedTask;
        }

        public virtual void DeleteRange(IEnumerable<TKey> keys, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            foreach (TKey key in keys)
                GetInternalDB().TryRemove(key, out _);
        }

        public virtual Task DeleteRangeAsync(IEnumerable<TKey> keys, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            foreach (TKey key in keys)
                GetInternalDB().TryRemove(key, out _);
            return Task.CompletedTask;
        }    }
}

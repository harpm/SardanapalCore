using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Collections;

namespace Sardanapal.Ef.UnitOfWork
{
    /// <summary>Restores the change tracker to its state before an unsuccessful service operation.</summary>
    public sealed class EFTrackedChanges(DbContext context) : IDisposable
    {
        private readonly EntrySnapshot[] _entries = context.ChangeTracker.Entries().Select(entry => new EntrySnapshot(entry)).ToArray();
        private bool _accepted;

        public void Accept()
        {
            _accepted = true;
        }

        public void Dispose()
        {
            if (_accepted)
            {
                return;
            }

            _accepted = true;
            ChangeTracker tracker = context.ChangeTracker;
            bool autoDetect = tracker.AutoDetectChangesEnabled;
            tracker.AutoDetectChangesEnabled = false;
            try
            {
                HashSet<object> existing = _entries.Select(snapshot => snapshot.Entry.Entity)
                    .ToHashSet(ReferenceEqualityComparer.Instance);
                foreach (EntityEntry entry in tracker.Entries().ToArray())
                {
                    if (!existing.Contains(entry.Entity))
                    {
                        entry.State = EntityState.Detached;
                    }
                }

                foreach (EntrySnapshot snapshot in _entries)
                {
                    snapshot.RestoreValues();
                }

                foreach (EntrySnapshot snapshot in _entries)
                {
                    snapshot.RestoreNavigations();
                }

                foreach (EntrySnapshot snapshot in _entries)
                {
                    snapshot.RestoreTracking();
                }
            }
            finally
            {
                tracker.AutoDetectChangesEnabled = autoDetect;
            }
        }

        private sealed class EntrySnapshot
        {
            private readonly EntityState _state;
            private readonly PropertyValues _currentValues;
            private readonly PropertyValues _originalValues;
            private readonly (string Name, bool Modified, bool Temporary)[] _properties;
            private readonly (string Name, object? Value, object[]? Items)[] _navigations;

            internal EntityEntry Entry { get; }

            internal EntrySnapshot(EntityEntry entry)
            {
                Entry = entry;
                _state = entry.State;
                _currentValues = entry.CurrentValues.Clone();
                _originalValues = entry.OriginalValues.Clone();
                _properties = entry.Properties.Select(property => (property.Metadata.Name, property.IsModified, property.IsTemporary)).ToArray();
                _navigations = entry.Navigations.Select(navigation =>
                    (navigation.Metadata.Name, navigation.CurrentValue, navigation.Metadata.IsCollection && navigation.CurrentValue is IEnumerable items
                        ? items.Cast<object>().ToArray() : null)).ToArray();
            }

            internal void RestoreValues()
            {
                // A failed hook may have saved an Added entry and assigned a permanent key.
                // Detach it before restoring the former temporary identity.
                if (_state == EntityState.Added && Entry.State != EntityState.Added)
                {
                    Entry.State = EntityState.Detached;
                }

                Entry.CurrentValues.SetValues(_currentValues);
                if (Entry.State == EntityState.Detached)
                {
                    Entry.State = _state == EntityState.Added ? EntityState.Added : EntityState.Unchanged;
                    Entry.CurrentValues.SetValues(_currentValues);
                }
            }

            internal void RestoreNavigations()
            {
                foreach ((string name, object? value, object[]? items) in _navigations)
                {
                    NavigationEntry navigation = Entry.Navigation(name);
                    if (navigation.Metadata.IsCollection && items is not null)
                    {
                        IClrCollectionAccessor accessor = navigation.Metadata.GetCollectionAccessor()!;
                        if (navigation.CurrentValue is IEnumerable current)
                        {
                            foreach (object item in current.Cast<object>().ToArray())
                            {
                                if (!items.Contains(item, ReferenceEqualityComparer.Instance))
                                {
                                    accessor.Remove(Entry.Entity, item);
                                }
                            }
                        }

                        foreach (object item in items)
                        {
                            accessor.Add(Entry.Entity, item, forMaterialization: false);
                        }
                    }
                    else if (!ReferenceEquals(navigation.CurrentValue, value))
                    {
                        navigation.CurrentValue = value;
                    }
                }
            }

            internal void RestoreTracking()
            {
                Entry.State = _state;
                Entry.CurrentValues.SetValues(_currentValues);
                Entry.OriginalValues.SetValues(_originalValues);
                foreach ((string name, bool modified, bool temporary) in _properties)
                {
                    PropertyEntry property = Entry.Property(name);
                    property.IsTemporary = temporary;
                    property.IsModified = modified;
                }
            }
        }
    }
}

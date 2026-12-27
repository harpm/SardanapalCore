using System.Reflection;
using Sardanapal.Contract.IModel;
using Sardanapal.Contract.IRepository;
using Sardanapal.Localization;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Service.Utilities
{
    internal static class RepositoryMutationPolicy
    {
        // Ordinary services that have not overridden either deletion policy retain their original
        // behavior on legacy repositories. A custom policy must never silently use that fallback.
        internal static bool HasCustomDeletePolicy(Type service, Type serviceBase, Type key, Type entity)
        {
            MethodInfo? publicPolicy = service.GetMethod("CanDelete", [key, typeof(CancellationToken)]);
            MethodInfo? entityPolicy = service.GetMethod("CanDeleteEntityAsync",
                BindingFlags.Instance | BindingFlags.NonPublic, null, [entity, typeof(CancellationToken)], null);
            return publicPolicy?.DeclaringType != serviceBase || entityPolicy?.DeclaringType != serviceBase;
        }

        internal static Task ExecuteWriteAsync(object repository, Func<CancellationToken, Task> operation, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return repository is IRepositoryWriteScope scope ? scope.ExecuteWriteAsync(operation, ct) : operation(ct);
        }

        internal static async Task DeleteAsync<TKey, TEntity>(
            ICrudRepository<TKey, TEntity> repository, TKey id,
            Func<TKey, CancellationToken, Task<IResponse<bool>>> canDelete,
            bool hasCustomPolicy, IResponse<bool> result, CancellationToken ct,
            Func<CancellationToken, Task>? beforeDelete = null)
            where TKey : IComparable<TKey>, IEquatable<TKey>
            where TEntity : class, IDomainModel, new()
        {
            bool deleted = false;
            await ExecuteWriteAsync(repository, async token =>
            {
                deleted = false;
                IResponse<bool> permission = await canDelete(id, token);
                if (!permission.IsSuccess)
                {
                    result.Set(permission.StatusCode, permission.DeveloperMessages, permission.UserMessage);
                    return;
                }
                if (!permission.Data)
                {
                    result.Set(StatusCode.Forbidden, [], "The entity cannot be deleted.");
                    return;
                }
                if (hasCustomPolicy && repository is not IRepositoryWriteScope)
                {
                    result.Set(StatusCode.Failed, ["The repository must implement IRepositoryWriteScope for guarded deletion."],
                        Messages.InternalError);
                    return;
                }

                token.ThrowIfCancellationRequested();
                if (beforeDelete is not null)
                {
                    await beforeDelete(token);
                }
                token.ThrowIfCancellationRequested();
                await repository.DeleteAsync(id, token);
                deleted = true;
            }, ct);
            if (deleted)
            {
                result.Set(StatusCode.Succeeded, true);
            }
        }
    }
}

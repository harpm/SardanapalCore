using System.Reflection;

namespace Sardanapal.Domain.Attributes;

/// <summary>
/// Reads the title of an entity from the property named by <see cref="EntityOptions.Title"/>.
/// </summary>
public static class EntityTitle
{
    /// <summary>
    /// Tries to read the title of <paramref name="entity"/>.
    /// A null property value is a successful, empty title.
    /// On failure <paramref name="error"/> describes why the title could not be resolved.
    /// </summary>
    public static bool TryRead<TEntity>(TEntity entity, out string title, out string error)
    {
        title = null;
        error = null;

        Type type = entity?.GetType() ?? typeof(TEntity);

        EntityOptions opt = type.GetCustomAttribute<EntityOptions>();
        if (opt == null)
        {
            error = $"{type.Name} has no {nameof(EntityOptions)} attribute.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(opt.Title))
        {
            error = $"{nameof(EntityOptions)} on {type.Name} does not define a Title property.";
            return false;
        }

        PropertyInfo property = type.GetProperty(opt.Title);
        if (property == null || property.GetIndexParameters().Length > 0)
        {
            error = $"{type.Name} has no property named '{opt.Title}'.";
            return false;
        }

        title = Convert.ToString(property.GetValue(entity)) ?? string.Empty;
        return true;
    }
}

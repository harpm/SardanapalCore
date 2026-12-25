// Licensed under the MIT license.


namespace Sardanapal.Localization;

public class ResourceHelper
{
    public static string CreateRabbitMQMessageHandled(string id, string date)
    {
        return string.Format(Messages.RabbitMQMessageHandled, id, date);
    }

    public static string CreateRabbitMQMessagePublished(string id, string date)
    {
        return string.Format(Messages.RabbitMQMessagePublished, id, date);
    }

    public static string CreateNotFoundByKeyMessage(object key)
    {
        return string.Format(Messages.NotFoundByKey, key);
    }

    public static string CreateFilterBetweenBoundsRequiredMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterBetweenBoundsRequired, field, typeName);
    }

    public static string CreateFilterComparisonValueRequiredMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterComparisonValueRequired, field, typeName);
    }

    public static string CreateFilterDynamicNoFilterableStringPropertyMessage(string typeName)
    {
        return string.Format(Messages.FilterDynamicNoFilterableStringProperty, typeName);
    }

    public static string CreateFilterEmptyOperatorTypeMessage(object filterOperator, string field, string typeName)
    {
        return string.Format(Messages.FilterEmptyOperatorType, filterOperator, field, typeName);
    }

    public static string CreateFilterFieldNotFilterableMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterFieldNotFilterable, field, typeName);
    }

    public static string CreateFilterInItemNotConvertibleMessage(object value, string field, string typeName)
    {
        return string.Format(Messages.FilterInItemNotConvertible, value, field, typeName);
    }

    public static string CreateFilterInListCreateFailedMessage(string field)
    {
        return string.Format(Messages.FilterInListCreateFailed, field);
    }

    public static string CreateFilterInNoValidValueMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterInNoValidValue, field, typeName);
    }

    public static string CreateFilterInNotSupportedMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterInNotSupported, field, typeName);
    }

    public static string CreateFilterInValueRequiredMessage(string field)
    {
        return string.Format(Messages.FilterInValueRequired, field);
    }

    public static string CreateFilterOperatorNotSupportedMessage(object filterOperator, string field, string typeName)
    {
        return string.Format(Messages.FilterOperatorNotSupported, filterOperator, field, typeName);
    }

    public static string CreateFilterOperatorUnknownMessage(object filterOperator)
    {
        return string.Format(Messages.FilterOperatorUnknown, filterOperator);
    }

    public static string CreateFilterStringOperatorOnNonStringMessage(object filterOperator, string field, string typeName)
    {
        return string.Format(Messages.FilterStringOperatorOnNonString, filterOperator, field, typeName);
    }

    public static string CreateFilterStringValueRequiredMessage(string field)
    {
        return string.Format(Messages.FilterStringValueRequired, field);
    }

    public static string CreateFilterUnknownFieldMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterUnknownField, field, typeName);
    }

    public static string CreateFilterValueConversionFailedMessage(object value, string? field, string typeName)
    {
        return string.Format(Messages.FilterValueConversionFailed, value, field, typeName);
    }

    public static string CreateFilterValueNotConvertibleMessage(string field, string typeName)
    {
        return string.Format(Messages.FilterValueNotConvertible, field, typeName);
    }
}

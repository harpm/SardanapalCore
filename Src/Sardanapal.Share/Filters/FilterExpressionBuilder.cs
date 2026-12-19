// Licensed under the MIT license.

using System.Reflection;
using System.Text.Json;
using System.Linq.Expressions;
using Sardanapal.Localization;

namespace Sardanapal.Share.Filters;

public static class FilterExpressionBuilder
{
    private static readonly BindingFlags _propertyBindingFlags = BindingFlags.Public | BindingFlags.Instance;

    public static Expression<Func<T, bool>>? Build<T>(FilterGroupVM? filter)
    {
        if (filter is null || filter.IsEmpty())
        {
            return null;
        }

        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
        Expression? body = BuildGroup<T>(filter, parameter);

        if (body is null)
        {
            return null;
        }

        return Expression.Lambda<Func<T, bool>>(body, parameter);
    }

    public static Expression<Func<T, bool>>? BuildDynamicSearch<T>(string? dynamicField)
    {
        if (string.IsNullOrWhiteSpace(dynamicField))
        {
            return null;
        }

        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
        Expression? body = null;

        foreach (PropertyInfo property in typeof(T).GetProperties(_propertyBindingFlags))
        {
            if (property.PropertyType != typeof(string) || property.GetCustomAttribute<FilterableAttribute>() is null)
            {
                continue;
            }

            MethodCallExpression containsCall = BuildIgnoreCaseContainsCall(Expression.Property(parameter, property), dynamicField);
            body = body is null ? containsCall : Expression.OrElse(body, containsCall);
        }

        if (body is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterDynamicNoFilterableStringPropertyMessage(typeof(T).Name));
        }

        return Expression.Lambda<Func<T, bool>>(body, parameter);
    }

    private static Expression? BuildGroup<T>(FilterGroupVM group, ParameterExpression parameter)
    {
        Expression? combined = null;

        if (group.Clauses != null)
        {
            foreach (FilterClauseVM clause in group.Clauses)
            {
                Expression predicate = BuildClause<T>(clause, parameter);
                combined = Combine(combined, predicate, group.Logic);
            }
        }

        if (group.Groups != null)
        {
            foreach (FilterGroupVM subGroup in group.Groups)
            {
                if (subGroup.IsEmpty())
                {
                    continue;
                }

                Expression? predicate = BuildGroup<T>(subGroup, parameter);
                combined = Combine(combined, predicate, group.Logic);
            }
        }

        if (group.Negate && combined is not null)
        {
            combined = Expression.Not(combined);
        }

        return combined;
    }

    private static Expression? Combine(Expression? current, Expression addition, FilterLogic logic)
    {
        if (current is null)
        {
            return addition;
        }

        return logic == FilterLogic.Or
            ? Expression.OrElse(current, addition)
            : Expression.AndAlso(current, addition);
    }

    private static Expression BuildClause<T>(FilterClauseVM clause, ParameterExpression parameter)
    {
        if (string.IsNullOrWhiteSpace(clause.Field))
        {
            throw new FilterExpressionException(Messages.FilterClauseFieldEmpty);
        }

        PropertyInfo? property = typeof(T).GetProperty(clause.Field, _propertyBindingFlags);

        if (property is null || !property.CanRead)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterUnknownFieldMessage(clause.Field, typeof(T).Name));
        }

        if (property.GetCustomAttribute<FilterableAttribute>() is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterFieldNotFilterableMessage(clause.Field, typeof(T).Name));
        }

        try
        {
            return BuildOperatorExpression(clause, Expression.Property(parameter, property));
        }
        catch (InvalidOperationException ex)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterOperatorNotSupportedMessage(clause.Operator, clause.Field, property.PropertyType.Name), ex);
        }
    }

    private static Expression BuildOperatorExpression(FilterClauseVM clause, MemberExpression member)
    {
        switch (clause.Operator)
        {
            case FilterOperator.Equals:
            case FilterOperator.NotEquals:
                return BuildEqualityExpression(clause, member);
            case FilterOperator.Contains:
            case FilterOperator.NotContains:
            case FilterOperator.StartsWith:
            case FilterOperator.EndsWith:
                return BuildStringExpression(clause, member);
            case FilterOperator.GreaterThan:
                return BuildComparisonExpression(clause, member, ExpressionType.GreaterThan);
            case FilterOperator.GreaterThanOrEqual:
                return BuildComparisonExpression(clause, member, ExpressionType.GreaterThanOrEqual);
            case FilterOperator.LessThan:
                return BuildComparisonExpression(clause, member, ExpressionType.LessThan);
            case FilterOperator.LessThanOrEqual:
                return BuildComparisonExpression(clause, member, ExpressionType.LessThanOrEqual);
            case FilterOperator.Between:
                return BuildBetweenExpression(clause, member);
            case FilterOperator.In:
                return BuildInExpression(clause, member);
            case FilterOperator.IsEmpty:
            case FilterOperator.IsNotEmpty:
                return BuildEmptyExpression(clause, member);
            default:
                throw new FilterExpressionException(
                    ResourceHelper.CreateFilterOperatorUnknownMessage(clause.Operator));
        }
    }

    private static Expression BuildEqualityExpression(FilterClauseVM clause, MemberExpression member)
    {
        if (!TryCoerceValue(clause.Value, member.Type, clause.Field, out object? value))
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterValueNotConvertibleMessage(clause.Field, member.Type.Name));
        }

        Expression equality = Expression.Equal(member, Expression.Constant(value, member.Type));

        return clause.Operator == FilterOperator.NotEquals
            ? Expression.Not(equality)
            : equality;
    }

    private static Expression BuildStringExpression(FilterClauseVM clause, MemberExpression member)
    {
        if (member.Type != typeof(string))
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterStringOperatorOnNonStringMessage(clause.Operator, clause.Field, member.Type.Name));
        }

        if (!TryCoerceValue(clause.Value, typeof(string), clause.Field, out object? value) || value is not string keyword)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterStringValueRequiredMessage(clause.Field));
        }

        MethodCallExpression call = clause.Operator switch
        {
            FilterOperator.StartsWith => Expression.Call(member, GetInstanceStartsWithMethod(), Expression.Constant(keyword, typeof(string))),
            FilterOperator.EndsWith => Expression.Call(member, GetInstanceEndsWithMethod(), Expression.Constant(keyword, typeof(string))),
            _ => BuildIgnoreCaseContainsCall(member, keyword)
        };

        return clause.Operator == FilterOperator.NotContains
            ? Expression.Not(call)
            : call;
    }

    private static MethodCallExpression BuildIgnoreCaseContainsCall(Expression instance, string keyword)
    {
        return Expression.Call(instance, GetInstanceContainsMethod()
            , Expression.Constant(keyword, typeof(string))
            , Expression.Constant(StringComparison.OrdinalIgnoreCase, typeof(StringComparison)));
    }

    private static Expression BuildComparisonExpression(FilterClauseVM clause, MemberExpression member, ExpressionType nodeType)
    {
        if (!TryCoerceValue(clause.Value, member.Type, clause.Field, out object? value) || value is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterComparisonValueRequiredMessage(clause.Field, member.Type.Name));
        }

        return Expression.MakeBinary(nodeType, member, Expression.Constant(value, member.Type));
    }

    private static Expression BuildBetweenExpression(FilterClauseVM clause, MemberExpression member)
    {
        if (!TryCoerceValue(clause.Value, member.Type, clause.Field, out object? lower) || lower is null
            || !TryCoerceValue(clause.UpperValue, member.Type, clause.Field, out object? upper) || upper is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterBetweenBoundsRequiredMessage(clause.Field, member.Type.Name));
        }

        BinaryExpression lowerBound = Expression.GreaterThanOrEqual(member, Expression.Constant(lower, member.Type));
        BinaryExpression upperBound = Expression.LessThanOrEqual(member, Expression.Constant(upper, member.Type));

        return Expression.AndAlso(lowerBound, upperBound);
    }

    private static Expression BuildInExpression(FilterClauseVM clause, MemberExpression member)
    {
        if (clause.Value is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterInValueRequiredMessage(clause.Field));
        }

        List<object?> values = CoerceList(clause, member.Type);

        if (values.Count == 0)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterInNoValidValueMessage(clause.Field, member.Type.Name));
        }

        Type listType = typeof(List<>).MakeGenericType(member.Type);
        object? listInstance = Activator.CreateInstance(listType);

        if (listInstance is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterInListCreateFailedMessage(clause.Field));
        }

        System.Collections.IList list = (System.Collections.IList)listInstance;

        foreach (object? value in values)
        {
            list.Add(value);
        }

        MethodInfo? containsMethod = listType.GetMethod(nameof(List<object>.Contains), new[] { member.Type });

        if (containsMethod is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterInNotSupportedMessage(clause.Field, member.Type.Name));
        }

        return Expression.Call(Expression.Constant(list, listType), containsMethod, member);
    }

    private static Expression BuildEmptyExpression(FilterClauseVM clause, MemberExpression member)
    {
        Expression? isEmpty = member.Type == typeof(string)
            ? BuildStringIsEmptyExpression(member)
            : BuildNullableIsEmptyExpression(member);

        if (isEmpty is null)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterEmptyOperatorTypeMessage(clause.Operator, clause.Field, member.Type.Name));
        }

        return clause.Operator == FilterOperator.IsNotEmpty
            ? Expression.Not(isEmpty)
            : isEmpty;
    }

    private static Expression BuildStringIsEmptyExpression(MemberExpression member)
    {
        BinaryExpression isNull = Expression.Equal(member, Expression.Constant(null, typeof(string)));
        BinaryExpression isEmptyString = Expression.Equal(member, Expression.Constant(string.Empty, typeof(string)));

        return Expression.OrElse(isNull, isEmptyString);
    }

    private static Expression? BuildNullableIsEmptyExpression(MemberExpression member)
    {
        if (Nullable.GetUnderlyingType(member.Type) is null)
        {
            return null;
        }

        return Expression.Equal(member, Expression.Constant(null, member.Type));
    }

    private static List<object?> CoerceList(FilterClauseVM clause, Type targetType)
    {
        IEnumerable<object?>? rawItems = null;

        if (clause.Value is JsonElement element && element.ValueKind == JsonValueKind.Array)
        {
            rawItems = element.EnumerateArray().Select(item => (object?)item);
        }
        else if (clause.Value is System.Collections.IEnumerable collection && clause.Value is not string)
        {
            rawItems = collection.Cast<object?>();
        }

        if (rawItems is null)
        {
            rawItems = new[] { clause.Value };
        }

        List<object?> values = new();

        foreach (object? rawItem in rawItems)
        {
            if (!TryCoerceValue(rawItem, targetType, clause.Field, out object? value))
            {
                throw new FilterExpressionException(
                    ResourceHelper.CreateFilterInItemNotConvertibleMessage(rawItem, clause.Field, targetType.Name));
            }

            values.Add(value);
        }

        return values;
    }

    private static bool TryCoerceValue(object? rawValue, Type targetType, string? field, out object? value)
    {
        value = null;
        Type innerType = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (rawValue is null)
        {
            return Nullable.GetUnderlyingType(targetType) is not null || !targetType.IsValueType;
        }

        if (rawValue is JsonElement element)
        {
            return TryCoerceJsonElement(element, innerType, field, out value);
        }

        if (innerType.IsInstanceOfType(rawValue))
        {
            value = rawValue;
            return true;
        }

        return TryCoercePlainValue(rawValue, innerType, field, out value);
    }

    private static bool TryCoerceJsonElement(JsonElement element, Type innerType, string? field, out object? value)
    {
        value = null;

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return TryCoercePlainValue(element.GetString(), innerType, field, out value);
            case JsonValueKind.Number:
                return TryCoercePlainValue(element.GetRawText(), innerType, field, out value);
            case JsonValueKind.True:
            case JsonValueKind.False:
                return TryCoercePlainValue(element.GetBoolean().ToString(), innerType, field, out value);
            default:
                return false;
        }
    }

    private static bool TryCoercePlainValue(object? rawValue, Type innerType, string? field, out object? value)
    {
        value = null;

        if (rawValue is null)
        {
            return false;
        }

        try
        {
            if (innerType == typeof(string))
            {
                value = Convert.ToString(rawValue, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            if (innerType.IsEnum)
            {
                value = rawValue is string enumName
                    ? Enum.Parse(innerType, enumName, true)
                    : Enum.ToObject(innerType, Convert.ChangeType(rawValue, Enum.GetUnderlyingType(innerType)
                        , System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }

            if (innerType == typeof(Guid) && rawValue is string guidText)
            {
                value = Guid.Parse(guidText);
                return true;
            }

            if (innerType == typeof(DateTime) && rawValue is string dateText)
            {
                value = DateTime.Parse(dateText, System.Globalization.CultureInfo.InvariantCulture
                    , System.Globalization.DateTimeStyles.RoundtripKind);
                return true;
            }

            if (innerType == typeof(DateTimeOffset) && rawValue is string offsetDateText)
            {
                value = DateTimeOffset.Parse(offsetDateText, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            if (innerType == typeof(TimeSpan) && rawValue is string timeText)
            {
                value = TimeSpan.Parse(timeText, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            if (innerType == typeof(DateOnly) && rawValue is string dateOnlyText)
            {
                value = DateOnly.Parse(dateOnlyText, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            if (innerType == typeof(TimeOnly) && rawValue is string timeOnlyText)
            {
                value = TimeOnly.Parse(timeOnlyText, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            if (innerType == typeof(char) && rawValue is string charText && charText.Length == 1)
            {
                value = charText[0];
                return true;
            }

            if (rawValue is IConvertible)
            {
                value = Convert.ChangeType(rawValue, innerType, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }

            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new FilterExpressionException(
                ResourceHelper.CreateFilterValueConversionFailedMessage(rawValue, field, innerType.Name), exception);
        }
    }

    private static readonly Lazy<MethodInfo> _instanceContainsMethod = new Lazy<MethodInfo>(typeof(string).GetMethods()
            .Where(m => m.Name == nameof(string.Contains) && m.GetParameters().Length == 2
                && m.GetParameters()[0].ParameterType == typeof(string)
                && m.GetParameters()[1].ParameterType == typeof(StringComparison))
            .First());

    private static MethodInfo GetInstanceContainsMethod()
    {
        return _instanceContainsMethod.Value;
    }

    private static readonly Lazy<MethodInfo> _instanceStartsWithMethod = new Lazy<MethodInfo>(typeof(string).GetMethods()
            .Where(m => m.Name == nameof(string.StartsWith) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(string))
            .First());

    private static MethodInfo GetInstanceStartsWithMethod()
    {
        return _instanceStartsWithMethod.Value;
    }

    private static readonly Lazy<MethodInfo> _instanceEndsWithMethod = new Lazy<MethodInfo>(typeof(string).GetMethods()
            .Where(m => m.Name == nameof(string.EndsWith) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(string))
            .First());

    private static MethodInfo GetInstanceEndsWithMethod()
    {
        return _instanceEndsWithMethod.Value;
    }
}

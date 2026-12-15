// Licensed under the MIT license.

namespace Sardanapal.Share.Filters;

public enum FilterOperator : byte
{
    Equals = 0,
    NotEquals = 1,
    Contains = 2,
    NotContains = 3,
    StartsWith = 4,
    EndsWith = 5,
    GreaterThan = 6,
    GreaterThanOrEqual = 7,
    LessThan = 8,
    LessThanOrEqual = 9,
    Between = 10,
    In = 11,
    IsEmpty = 12,
    IsNotEmpty = 13
}

public enum FilterLogic : byte
{
    And = 0,
    Or = 1
}

public record FilterClauseVM
{
    public string? Field { get; set; }
    public FilterOperator Operator { get; set; } = FilterOperator.Equals;
    public object? Value { get; set; }
    public object? UpperValue { get; set; }
}

public record FilterGroupVM
{
    public FilterLogic Logic { get; set; } = FilterLogic.And;
    public bool Negate { get; set; }
    public List<FilterClauseVM>? Clauses { get; set; }
    public List<FilterGroupVM>? Groups { get; set; }

    public bool IsEmpty()
    {
        return (Clauses is null || Clauses.Count == 0)
            && (Groups is null || Groups.Count == 0);
    }
}

using System.Linq.Expressions;
using System.Text.Json;
using FluentAssertions;
using Sardanapal.Share.Filters;
using Xunit;

namespace Sardanapal.Share.Tests.Unit;

public class FilterExpressionBuilderTests
{
    private enum Category
    {
        Food = 0,
        Tool = 1,
        Book = 2
    }

    private class Product
    {
        [Filterable]
        public string? Name { get; set; }

        [Filterable]
        public int Price { get; set; }

        [Filterable]
        public int? Stock { get; set; }

        [Filterable]
        public DateTime CreatedOn { get; set; }

        [Filterable]
        public Guid OwnerId { get; set; }

        [Filterable]
        public Category Category { get; set; }

        [Filterable]
        public bool IsAvailable { get; set; }

        public string? Secret { get; set; }
    }

    private static readonly Guid _ownerA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _ownerB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static List<Product> CreateProducts()
    {
        return new List<Product>
        {
            new()
            {
                Name = "hammer", Price = 30, Stock = 5,
                CreatedOn = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerA, Category = Category.Tool, IsAvailable = true
            },
            new()
            {
                Name = "apple", Price = 5, Stock = null,
                CreatedOn = new DateTime(2024, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerB, Category = Category.Food, IsAvailable = false
            },
            new()
            {
                Name = "hammer xl", Price = 45, Stock = 12,
                CreatedOn = new DateTime(2024, 7, 20, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerB, Category = Category.Tool, IsAvailable = true
            },
            new()
            {
                Name = "novel", Price = 15, Stock = 0,
                CreatedOn = new DateTime(2023, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerA, Category = Category.Book, IsAvailable = true
            }
        };
    }

    private static List<Product> Run(FilterGroupVM? filter, List<Product>? data = null)
    {
        Expression<Func<Product, bool>>? predicate = FilterExpressionBuilder.Build<Product>(filter);
        predicate.Should().NotBeNull();
        return (data ?? CreateProducts()).Where(predicate!.Compile()).ToList();
    }

    [Fact]
    public void Build_ShouldReturnNull_WhenFilterIsNull()
    {
        FilterExpressionBuilder.Build<Product>(null).Should().BeNull();
    }

    [Fact]
    public void Build_ShouldReturnNull_WhenGroupIsEmpty()
    {
        FilterExpressionBuilder.Build<Product>(new FilterGroupVM()).Should().BeNull();
        FilterExpressionBuilder.Build<Product>(new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>()
        }).Should().BeNull();
    }

    [Fact]
    public void Equals_ShouldFilterMatchingValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.Equals, Value = 30 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("hammer");
    }

    [Fact]
    public void NotEquals_ShouldExcludeMatchingValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Category), Operator = FilterOperator.NotEquals, Value = (int)Category.Tool }
            }
        };

        List<Product> result = Run(filter);

        result.Should().OnlyContain(p => p.Category != Category.Tool);
    }

    [Fact]
    public void Contains_ShouldFilterStringValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.Contains, Value = "ham" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.Name!.Contains("ham"));
    }

    [Fact]
    public void NotContains_ShouldExcludeStringValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.NotContains, Value = "ham" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().OnlyContain(p => !p.Name!.Contains("ham"));
    }

    [Fact]
    public void Contains_ShouldMatchIgnoringCase()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.Contains, Value = "HAM" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.Name!.Contains("ham", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void StartsWith_And_EndsWith_ShouldFilterStringBounds()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.StartsWith, Value = "ham" },
                new() { Field = nameof(Product.Name), Operator = FilterOperator.EndsWith, Value = "l" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("hammer xl");
    }

    [Fact]
    public void ComparisonOperators_ShouldFilterNumerics()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.GreaterThan, Value = 10 },
                new() { Field = nameof(Product.Price), Operator = FilterOperator.LessThan, Value = 40 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.Price > 10 && p.Price < 40);
    }

    [Fact]
    public void Comparison_ShouldTreatNullNullableAsNoMatch()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Stock), Operator = FilterOperator.GreaterThan, Value = 5 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("hammer xl");
    }

    [Fact]
    public void Between_ShouldFilterRangeInclusively()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.Between, Value = 15, UpperValue = 45 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(3);
        result.Should().OnlyContain(p => p.Price >= 15 && p.Price <= 45);
    }

    [Fact]
    public void Between_ShouldCoerceJsonElementDates()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new()
                {
                    Field = nameof(Product.CreatedOn), Operator = FilterOperator.Between,
                    Value = JsonDocument.Parse("\"2024-04-01T00:00:00Z\"").RootElement,
                    UpperValue = JsonDocument.Parse("\"2024-08-01T00:00:00Z\"").RootElement
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.CreatedOn >= new DateTime(2024, 4, 1) && p.CreatedOn <= new DateTime(2024, 8, 1));
    }

    [Fact]
    public void In_ShouldFilterJsonElementArrayValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new()
                {
                    Field = nameof(Product.OwnerId), Operator = FilterOperator.In,
                    Value = JsonSerializer.SerializeToElement(new[] { _ownerA.ToString(), _ownerB.ToString() })
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(4);
    }

    [Fact]
    public void In_ShouldFilterSingleCoercedValue()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new()
                {
                    Field = nameof(Product.Category), Operator = FilterOperator.In,
                    Value = "Book"
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("novel");
    }

    [Fact]
    public void Equals_ShouldCoerceJsonElementGuidAndEnum()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new()
                {
                    Field = nameof(Product.OwnerId), Operator = FilterOperator.Equals,
                    Value = JsonDocument.Parse("\"" + _ownerA.ToString() + "\"").RootElement
                },
                new()
                {
                    Field = nameof(Product.Category), Operator = FilterOperator.Equals,
                    Value = JsonDocument.Parse("\"Tool\"").RootElement
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("hammer");
    }

    [Fact]
    public void IsEmpty_ShouldMatchNullAndEmptyStrings()
    {
        var data = new List<Product>
        {
            new() { Name = null },
            new() { Name = "" },
            new() { Name = "value" }
        };

        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.IsEmpty }
            }
        };

        List<Product> result = Run(filter, data);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => string.IsNullOrEmpty(p.Name));
    }

    [Fact]
    public void IsNotEmpty_ShouldExcludeNullAndEmptyStrings()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.IsNotEmpty }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(4);
    }

    [Fact]
    public void IsEmpty_ShouldMatchNullNullableValues()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Stock), Operator = FilterOperator.IsEmpty }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("apple");
    }

    [Fact]
    public void GroupLogicAnd_ShouldRequireAllClauses()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.And,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Category), Operator = FilterOperator.Equals, Value = (int)Category.Tool },
                new() { Field = nameof(Product.IsAvailable), Operator = FilterOperator.Equals, Value = true }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.Category == Category.Tool && p.IsAvailable);
    }

    [Fact]
    public void GroupLogicOr_ShouldMatchAnyClause()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.Or,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.StartsWith, Value = "app" },
                new() { Field = nameof(Product.Name), Operator = FilterOperator.StartsWith, Value = "nov" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.Name == "apple" || p.Name == "novel");
    }

    [Fact]
    public void NestedGroups_ShouldCombineWithParentLogic()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.And,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.IsAvailable), Operator = FilterOperator.Equals, Value = true }
            },
            Groups = new List<FilterGroupVM>
            {
                new()
                {
                    Logic = FilterLogic.Or,
                    Clauses = new List<FilterClauseVM>
                    {
                        new() { Field = nameof(Product.Price), Operator = FilterOperator.LessThan, Value = 20 },
                        new() { Field = nameof(Product.Name), Operator = FilterOperator.Contains, Value = "xl" }
                    }
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => p.IsAvailable && (p.Price < 20 || p.Name!.Contains("xl")));
    }

    [Fact]
    public void NegatedGroup_ShouldInvertClauseResults()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.And,
            Negate = true,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.LessThan, Value = 100 },
                new() { Field = nameof(Product.Price), Operator = FilterOperator.GreaterThan, Value = 20 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => !(p.Price < 100 && p.Price > 20));
    }

    [Fact]
    public void NegatedGroup_ShouldTreatNullNullableAsMatch()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.And,
            Negate = true,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Stock), Operator = FilterOperator.GreaterThan, Value = 3 },
                new() { Field = nameof(Product.Stock), Operator = FilterOperator.LessThan, Value = 100 }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => !(p.Stock > 3 && p.Stock < 100));
        result.Should().Contain(p => p.Name == "apple" && p.Stock == null);
    }

    [Fact]
    public void NegatedGroup_ShouldInvertOrLogic()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.Or,
            Negate = true,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.StartsWith, Value = "app" },
                new() { Field = nameof(Product.Name), Operator = FilterOperator.StartsWith, Value = "nov" }
            }
        };

        List<Product> result = Run(filter);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(p => !(p.Name!.StartsWith("app") || p.Name!.StartsWith("nov")));
    }

    [Fact]
    public void NegatedGroup_ShouldCombineWithParentLogic()
    {
        var filter = new FilterGroupVM
        {
            Logic = FilterLogic.And,
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.IsAvailable), Operator = FilterOperator.Equals, Value = true }
            },
            Groups = new List<FilterGroupVM>
            {
                new()
                {
                    Logic = FilterLogic.Or,
                    Negate = true,
                    Clauses = new List<FilterClauseVM>
                    {
                        new() { Field = nameof(Product.Price), Operator = FilterOperator.LessThan, Value = 20 },
                        new() { Field = nameof(Product.Name), Operator = FilterOperator.Contains, Value = "xl" }
                    }
                }
            }
        };

        List<Product> result = Run(filter);

        result.Should().ContainSingle().Which.Name.Should().Be("hammer");
        result.Should().OnlyContain(p => p.IsAvailable && !(p.Price < 20 || p.Name!.Contains("xl")));
    }

    [Fact]
    public void Negate_OnEmptyGroup_ShouldBuildNull()
    {
        FilterExpressionBuilder.Build<Product>(new FilterGroupVM { Negate = true }).Should().BeNull();
    }

    [Fact]
    public void Build_ShouldThrow_WhenFieldIsUnknown()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = "NoSuchProperty", Operator = FilterOperator.Equals, Value = 1 }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'NoSuchProperty'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenClauseFieldIsEmpty()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = "  ", Operator = FilterOperator.Equals, Value = 1 }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>();
    }

    [Fact]
    public void Build_ShouldThrow_WhenFieldIsNotFilterable()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Secret), Operator = FilterOperator.Equals, Value = "leak" }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Secret'*[Filterable]*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenValueIsUncoercible()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.Equals, Value = "not a number" }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Price'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenComparisonIsAppliedToUnsupportedType()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Name), Operator = FilterOperator.GreaterThan, Value = "a" }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'GreaterThan'*'Name'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenStringOperatorIsAppliedToNonStringProperty()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.Contains, Value = "1" }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Contains'*'Price'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenInHasNoCoercibleValue()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new()
                {
                    Field = nameof(Product.Price), Operator = FilterOperator.In,
                    Value = JsonSerializer.SerializeToElement(new[] { "one", "two" })
                }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Price'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenIsEmptyIsAppliedToNonNullableValueProperty()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.IsEmpty }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'IsEmpty'*'Price'*");
    }

    [Fact]
    public void Build_ShouldThrow_WhenComparisonValueIsNull()
    {
        var filter = new FilterGroupVM
        {
            Clauses = new List<FilterClauseVM>
            {
                new() { Field = nameof(Product.Price), Operator = FilterOperator.GreaterThan }
            }
        };

        Action act = () => FilterExpressionBuilder.Build<Product>(filter);

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Price'*");
    }

    [Fact]
    public void BuildDynamicSearch_ShouldReturnNull_WhenKeywordIsMissing()
    {
        FilterExpressionBuilder.BuildDynamicSearch<Product>(null).Should().BeNull();
        FilterExpressionBuilder.BuildDynamicSearch<Product>("").Should().BeNull();
        FilterExpressionBuilder.BuildDynamicSearch<Product>("   ").Should().BeNull();
    }

    [Fact]
    public void BuildDynamicSearch_ShouldMatchAnyFilterableStringProperty()
    {
        var data = new List<Product>
        {
            new() { Name = "hammer", Secret = "apple" },
            new() { Name = "novel", Secret = "hammer" },
            new() { Name = "pencil" }
        };

        Expression<Func<Product, bool>>? predicate = FilterExpressionBuilder.BuildDynamicSearch<Product>("ham");
        predicate.Should().NotBeNull();

        List<Product> result = data.Where(predicate!.Compile()).ToList();

        result.Should().ContainSingle().Which.Name.Should().Be("hammer");
    }

    [Fact]
    public void BuildDynamicSearch_ShouldMatchIgnoringCase()
    {
        Expression<Func<Product, bool>>? predicate = FilterExpressionBuilder.BuildDynamicSearch<Product>("HAM");
        predicate.Should().NotBeNull();

        List<Product> result = CreateProducts().Where(predicate!.Compile()).ToList();

        result.Should().HaveCount(2);
    }

    [Fact]
    public void BuildDynamicSearch_ShouldThrow_WhenNoFilterableStringPropertyExists()
    {
        Action act = () => FilterExpressionBuilder.BuildDynamicSearch<Version>("1.0");

        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*[Filterable]*");
    }
}

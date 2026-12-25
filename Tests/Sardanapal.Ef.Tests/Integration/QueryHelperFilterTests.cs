using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sardanapal.Contract.IModel;
using Sardanapal.Domain.Model;
using Sardanapal.Ef.Helper;
using Sardanapal.Ef.Translation;
using Sardanapal.Share.Filters;
using Sardanapal.ViewModel.Models;
using Xunit;

namespace Sardanapal.Ef.Tests.Integration;

public class QueryHelperFilterTests
{
    public record TestSearchVM
    {
    }

    public class FilterItem : BaseEntityModel<int>, IBaseEntityModel<int>
    {
        [Filterable]
        public string? Name { get; set; }

        [Filterable]
        public int Price { get; set; }

        [Filterable]
        public DateTime CreatedOn { get; set; }

        [Filterable]
        public Guid OwnerId { get; set; }

        public string? Secret { get; set; }
    }

    public class FilterDbContext : DbContext
    {
        public DbSet<FilterItem> Items => Set<FilterItem>();

        public FilterDbContext(DbContextOptions<FilterDbContext> options) : base(options)
        {
        }
    }

    private static async Task<(FilterDbContext ctx, SqliteConnection conn)> CreateContextAsync(string dbName)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FilterDbContext>()
            .UseSqlite(connection)
            .UseSdStringComparisonTranslator()
            .Options;
        var ctx = new FilterDbContext(options);
        await ctx.Database.EnsureCreatedAsync();
        return (ctx, connection);
    }

    private static readonly Guid _ownerA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _ownerB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static async Task<FilterDbContext> SeedAsync(string dbName)
    {
        var (ctx, _) = await CreateContextAsync(dbName);
        ctx.Items.AddRange(
            new FilterItem
            {
                Id = 1,
                Name = "hammer",
                Price = 30,
                CreatedOn = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerA
            },
            new FilterItem
            {
                Id = 2,
                Name = "apple",
                Price = 5,
                CreatedOn = new DateTime(2024, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerB
            },
            new FilterItem
            {
                Id = 3,
                Name = "hammer xl",
                Price = 45,
                CreatedOn = new DateTime(2024, 7, 20, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerB
            },
            new FilterItem
            {
                Id = 4,
                Name = "novel",
                Price = 15,
                CreatedOn = new DateTime(2023, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                OwnerId = _ownerA
            });
        await ctx.SaveChangesAsync();
        return ctx;
    }

    [Fact]
    public async Task ApplyFilters_ShouldTranslateContainsAndBetweenToSql()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ShouldTranslateContainsAndBetweenToSql));

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(FilterItem.Name), Operator = FilterOperator.Contains, Value = "ham" },
                    new() { Field = nameof(FilterItem.Price), Operator = FilterOperator.Between, Value = 20, UpperValue = 40 }
                }
            }
        };

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().ContainSingle().Which.Id.Should().Be(1);
    }

    [Fact]
    public async Task ApplyFilters_ShouldTranslateInWithJsonArrayToSql()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ShouldTranslateInWithJsonArrayToSql));

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new()
                    {
                        Field = nameof(FilterItem.OwnerId), Operator = FilterOperator.In,
                        Value = JsonSerializer.SerializeToElement(new[] { _ownerA.ToString() })
                    }
                }
            }
        };

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().HaveCount(2);
        result.Should().OnlyContain(x => x.OwnerId == _ownerA);
    }

    [Fact]
    public async Task ApplyFilters_ShouldTranslateOrGroupsAndDateComparisonToSql()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ShouldTranslateOrGroupsAndDateComparisonToSql));

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Logic = FilterLogic.Or,
                Clauses = new List<FilterClauseVM>
                {
                    new()
                    {
                        Field = nameof(FilterItem.CreatedOn), Operator = FilterOperator.GreaterThan,
                        Value = JsonDocument.Parse("\"2024-04-01T00:00:00Z\"").RootElement
                    },
                    new() { Field = nameof(FilterItem.Name), Operator = FilterOperator.StartsWith, Value = "app" }
                }
            }
        };

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().HaveCount(2);
        result.Should().OnlyContain(x => x.CreatedOn > new DateTime(2024, 4, 1) || x.Name!.StartsWith("app"));
    }

    [Fact]
    public async Task ApplyFilters_ShouldTranslateDynamicFieldToSql()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ShouldTranslateDynamicFieldToSql));

        var searchModel = new GridSearchModelVM<int, TestSearchVM> { DynamicField = "nov" };

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().ContainSingle().Which.Id.Should().Be(4);
    }

    [Fact]
    public void ApplyFilters_ShouldThrow_WhenFilterReferencesNonFilterableProperty()
    {
        // Arrange
        FilterItem[] items = Array.Empty<FilterItem>();

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(FilterItem.Secret), Operator = FilterOperator.Equals, Value = "leak" },
                    new() { Field = nameof(FilterItem.Price), Operator = FilterOperator.Equals, Value = 5 }
                }
            }
        };

        // Act
        Action act = () => items.AsQueryable().ApplyFilters<int, FilterItem>(searchModel);

        // Assert - the filter error must surface instead of being silently swallowed
        act.Should().Throw<FilterExpressionException>()
            .WithMessage("*'Secret'*[Filterable]*");
    }

    [Fact]
    public async Task ApplyFilters_ShouldTranslateNegatedGroupToSql()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ShouldTranslateNegatedGroupToSql));

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Logic = FilterLogic.And,
                Negate = true,
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(FilterItem.Price), Operator = FilterOperator.LessThan, Value = 100 },
                    new() { Field = nameof(FilterItem.Price), Operator = FilterOperator.GreaterThan, Value = 12 }
                }
            }
        };

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().ContainSingle().Which.Id.Should().Be(2);
        result.Should().OnlyContain(x => !(x.Price < 100 && x.Price > 12));
    }

    [Fact]
    public async Task ApplyFilters_ThenSearch_ShouldCountAndPageTheFilteredSet()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_ThenSearch_ShouldCountAndPageTheFilteredSet));

        var searchModel = new GridSearchModelVM<int, TestSearchVM>
        {
            SortId = nameof(FilterItem.Id),
            PageIndex = 1,
            PageSize = 2,
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(FilterItem.Price), Operator = FilterOperator.GreaterThan, Value = 12 }
                }
            }
        };

        // Act - the same pipeline the CRUD bases run: ApplyFilters -> Count -> sort/page
        IQueryable<FilterItem> filtered = ctx.Items.ApplyFilters<int, FilterItem>(searchModel);
        int totalCount = await filtered.CountAsync();
        List<FilterItem> page = await QueryHelper.Search(filtered, searchModel).ToListAsync();

        // Assert
        totalCount.Should().Be(3);
        page.Should().ContainSingle().Which.Id.Should().Be(4);
    }

    [Fact]
    public async Task ApplyFilters_WithNullFilter_ShouldReturnTheOriginalQuery()
    {
        // Arrange
        FilterDbContext ctx = await SeedAsync(nameof(ApplyFilters_WithNullFilter_ShouldReturnTheOriginalQuery));

        // Act
        IQueryable<FilterItem> query = ctx.Items.ApplyFilters<int, FilterItem>(null);

        // Assert
        List<FilterItem> result = await query.ToListAsync();
        result.Should().HaveCount(4);
    }
}

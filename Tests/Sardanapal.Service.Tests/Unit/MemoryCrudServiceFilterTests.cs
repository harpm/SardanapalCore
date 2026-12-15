using AutoMapper;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Sardanapal.Contract.IModel;
using Sardanapal.Domain.Model;
using Sardanapal.Service.Repository;
using Sardanapal.Share.Filters;
using Sardanapal.ViewModel.Models;
using Sardanapal.ViewModel.Response;
using Xunit;

namespace Sardanapal.Service.Tests.Unit;

public class MemoryCrudServiceFilterTests
{
    public class Item : BaseEntityModel<int>, IBaseEntityModel<int>
    {
        [Filterable]
        public string? Name { get; set; }

        [Filterable]
        public int Price { get; set; }

        public string? Secret { get; set; }
    }

    public class ItemVM
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public int Price { get; set; }
    }

    public class ItemNewVM
    {
        public string? Name { get; set; }
        public int Price { get; set; }
    }

    public class ItemEditableVM
    {
        public string? Name { get; set; }
        public int Price { get; set; }
    }

    public record ItemSearchVM
    {
    }

    public class ItemRepo : MemoryRepositoryBase<int, Item>
    {
    }

    public class ItemProfile : Profile
    {
        public ItemProfile()
        {
            CreateMap<ItemNewVM, Item>();
            CreateMap<Item, ItemVM>();
            CreateMap<Item, ItemEditableVM>();
            CreateMap<ItemEditableVM, Item>();
        }
    }

    public class ItemService
        : MemoryCrudServiceBase<ItemRepo, int, Item, ItemSearchVM, ItemVM, ItemNewVM, ItemEditableVM>
    {
        public ItemService(ItemRepo repository, IMapper mapper, ILogger logger)
            : base(repository, mapper, logger)
        {
        }

        protected override string ServiceName => "ItemService";

        protected override IEnumerable<Item> Search(IEnumerable<Item> entities, ItemSearchVM searchVM)
        {
            return entities;
        }
    }

    public class HiddenExcludingItemService : ItemService
    {
        public HiddenExcludingItemService(ItemRepo repository, IMapper mapper, ILogger logger)
            : base(repository, mapper, logger)
        {
        }

        protected override IEnumerable<Item> Search(IEnumerable<Item> entities, ItemSearchVM searchVM)
        {
            return entities.Where(e => e.Name != "hidden");
        }
    }

    private static async Task<ItemRepo> SeedItemsAsync()
    {
        var repo = new ItemRepo();
        await repo.AddAsync(new Item { Id = 1, Name = "hammer", Price = 30 });
        await repo.AddAsync(new Item { Id = 2, Name = "hidden", Price = 10 });
        await repo.AddAsync(new Item { Id = 3, Name = "hammer xl", Price = 45 });
        await repo.AddAsync(new Item { Id = 4, Name = "novel", Price = 15 });
        return repo;
    }

    [Fact]
    public async Task GetAll_ShouldApplyAdvancedFilterToListAndTotalCount()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new ItemService(repo, mapper, logger);

        var searchModel = new GridSearchModelVM<int, ItemSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(Item.Name), Operator = FilterOperator.Contains, Value = "ham" }
                }
            }
        };

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(searchModel);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Data!.List.Should().HaveCount(2);
        result.Data.List.Should().OnlyContain(x => x.Name!.Contains("ham"));
        result.Data.SearchModel.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetAll_ShouldPageAfterFiltering()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new ItemService(repo, mapper, logger);

        var searchModel = new GridSearchModelVM<int, ItemSearchVM>
        {
            SortId = nameof(Item.Name),
            PageIndex = 1,
            PageSize = 2,
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(Item.Price), Operator = FilterOperator.GreaterThan, Value = 12 }
                }
            }
        };

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(searchModel);

        // Assert - filter keeps 3 items sorted by name; page 2 of size 2 holds the last one
        result.IsSuccess.Should().BeTrue();
        result.Data!.List.Should().ContainSingle().Which.Id.Should().Be(4);
        result.Data.SearchModel.TotalCount.Should().Be(3);
    }

    [Fact]
    public async Task GetAll_ShouldComposeAdvancedFilterWithCustomSearch()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new HiddenExcludingItemService(repo, mapper, logger);

        var searchModel = new GridSearchModelVM<int, ItemSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(Item.Price), Operator = FilterOperator.LessThan, Value = 40 }
                }
            }
        };

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(searchModel);

        // Assert - the filter keeps ids 1, 2, 4; the domain Search removes the hidden one
        result.IsSuccess.Should().BeTrue();
        result.Data!.List.Should().HaveCount(2);
        result.Data.List.Should().OnlyContain(x => x.Id != 2);
        result.Data.SearchModel.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetAll_ShouldApplyDynamicFieldToFilterableStringProperties()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new ItemService(repo, mapper, logger);

        var searchModel = new GridSearchModelVM<int, ItemSearchVM>
        {
            DynamicField = "nov"
        };

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(searchModel);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Data!.List.Should().ContainSingle().Which.Name.Should().Be("novel");
        result.Data.SearchModel.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetAll_ShouldFailWithExceptionStatus_WhenFilterReferencesNonFilterableProperty()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new ItemService(repo, mapper, logger);

        var searchModel = new GridSearchModelVM<int, ItemSearchVM>
        {
            Filter = new FilterGroupVM
            {
                Clauses = new List<FilterClauseVM>
                {
                    new() { Field = nameof(Item.Secret), Operator = FilterOperator.Equals, Value = "leak" }
                }
            }
        };

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(searchModel);

        // Assert - the filter error must surface instead of being silently swallowed
        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(StatusCode.Exception);
        result.DeveloperMessages.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task GetAll_WithoutFilter_ShouldBehaveAsBefore()
    {
        // Arrange
        ItemRepo repo = await SeedItemsAsync();
        var mapper = new Mapper(new MapperConfiguration(c => c.AddProfile<ItemProfile>()));
        var logger = Substitute.For<ILogger>();
        var service = new ItemService(repo, mapper, logger);

        // Act
        IResponse<GridVM<int, ItemVM>> result = await service.GetAll<ItemVM>(null);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Data!.List.Should().HaveCount(4);
        result.Data.SearchModel.TotalCount.Should().Be(4);
    }
}

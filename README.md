# Sardanapal Core

## Overview

Sardanapal Core is a reusable .NET 8 framework for building business applications. It provides standardized service responses, domain model and persistence contracts, reusable CRUD and panel services, Entity Framework Core infrastructure, LINQ utilities, validation, and ASP.NET Core integration.

Applications can combine these independently distributed NuGet packages according to their needs. A typical application follows this flow:

```mermaid
flowchart LR
    A[HTTP endpoint or consumer] --> B[Service]
    B --> C[Repository]
    C --> D[Storage]
    B --> E[IResponse]
    E --> A
```

Services implement business rules and return `IResponse` results. Repositories handle storage, and EF-based applications use a unit of work and database manager to configure models and save changes. View models and grid contracts standardize data exchange between services and their consumers.

## Installation

The current release configuration specifies version `1.5.0`. Configure access to the GitHub Packages NuGet feed at `https://nuget.pkg.github.com/harpm/index.json`. Contact `arsalan.hadidi1379@gmail.com` for package access. Once the feed is configured, install the packages required by your application. For example:

```bash
dotnet add package Sardanapal.Contract --version 1.5.0
dotnet add package Sardanapal.Domain --version 1.5.0
dotnet add package Sardanapal.Service --version 1.5.0
dotnet add package Sardanapal.Ef --version 1.5.0
```

The release configuration also produces `-debug` packages for debugging. Use the same version across related Sardanapal packages.

## API reference

The reference progresses from foundational contracts and utilities to persistence, service composition and HTTP integration. Examples use `Product` as an application entity, `ProductVM` as its detail/list view model, `NewProductVM` and `EditableProductVM` for writes, and `ProductSearchVM` for search criteria. Example variables such as `logger`, `ct`, and `mapper` are supplied by the consuming application.

### 1. `IResponse.StatusCode` and `IResponse.OperationType`

**Package** `Sardanapal.ViewModel` · **Namespace** `Sardanapal.ViewModel.Response`

These byte enums classify the outcome and purpose of a service operation. Their numeric values are part of the shared response protocol and must remain stable.

| Status code | Value | Meaning |
| --- | ---: | --- |
| `Succeeded` | 0 | The operation completed successfully. |
| `Failed` | 1 | The operation could not complete its intended work. |
| `Canceled` | 3 | The operation was canceled. |
| `NotExists` | 4 | The requested resource does not exist. |
| `Exception` | 5 | An exception occurred during execution. |
| `Duplicate` | 6 | A duplicate was encountered. |
| `Forbidden` | 7 | The operation is forbidden. |
| `Conflict` | 8 | The entity was modified or deleted by another operation. |

| Operation type | Value | Meaning |
| --- | ---: | --- |
| `Fetch` | 0 | Read data. |
| `Add` | 1 | Create data. |
| `Edit` | 2 | Change existing data. |
| `Delete` | 3 | Remove data. |
| `Function` | 4 | Execute another business operation. |

Set the operation type when creating a response and explicitly set its status when the outcome is known. These statuses describe application results independently of HTTP status codes. Consumers can inspect them directly.

```csharp
if (response.StatusCode == StatusCode.NotExists)
{
    // Handle a missing resource.
}
```

### 2. Exception extension methods (`Exceptions`)

**Package** `Sardanapal.Share` · **Namespace** `Sardanapal.Share.Extensions`

`GetHierarchicalMessages()` extracts an exception's message and stack trace, then follows its `InnerException` chain. It returns an array with one formatted entry for each exception. A null exception produces an empty array.

```csharp
using Sardanapal.Share.Extensions;

try
{
    PerformOperation();
}
catch (Exception ex)
{
    string[] details = ex.GetHierarchicalMessages();
    logger.LogError(ex, "Operation failed");
}
```

The response framework uses this method to populate `DeveloperMessages`. These details can contain internal application information, so handle them according to the consuming application's diagnostic policy.

### 3. `IResponse` and `IResponse<TValue>`

**Package** `Sardanapal.ViewModel` · **Namespace** `Sardanapal.ViewModel.Response`

`IResponse` is the common contract for service results. `IResponse<TValue>` extends it with typed data and execution helpers. `Response<TValue>` implements the generic contract, and `Response` is a convenience implementation for boolean results.

| Member | Purpose |
| --- | --- |
| `ServiceName` | Identifies the service that produced the response. |
| `StatusCode` | Describes the outcome. |
| `OperationType` | Classifies the operation. |
| `IsSuccess` | True when the status is `Succeeded`. |
| `DeveloperMessages` | Diagnostic details. |
| `UserMessage` | User-facing message. |
| `Data` | Typed payload on `IResponse<TValue>`. |

Use `Fill` for synchronous work and `FillAsync` for asynchronous work. Call `Set` explicitly for each expected outcome. These helpers translate cancellation into `Canceled`, `DataConflictException` into `Conflict`, and other exceptions into `Exception`, with logging through the supplied `ILogger`. Overloads with an error callback support custom exception handling while retaining cancellation and conflict handling.

```csharp
using Sardanapal.ViewModel.Response;

public async Task<IResponse<ProductVM>> GetProductAsync(int id, CancellationToken ct)
{
    IResponse<ProductVM> result = new Response<ProductVM>(
        "ProductService", OperationType.Fetch, _logger);

    return await result.FillAsync(async () =>
    {
        ProductVM product = await LoadProductAsync(id, ct);
        if (product is null)
        {
            result.Set(StatusCode.NotExists, Array.Empty<string>(), "Product not found.");
            return;
        }

        result.Set(StatusCode.Succeeded, product);
    });
}
```

For boolean outcomes, use `new Response("ProductService", OperationType.Function, logger)`. `ConvertTo<T>(target)` copies response metadata into another response, including status and messages. Supply the destination data separately if needed.

### 4. `IDomainModel`

**Package** `Sardanapal.Contract` · **Namespace** `Sardanapal.Contract.IModel`

This marker interface is the simplest domain model contract and requires no properties. Very basic entities should implement it. Framework components such as the unit of work use it to identify domain models while the application defines their specific fields and identity.

```csharp
using Sardanapal.Contract.IModel;

public class ProductCategory : IDomainModel
{
    public int CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
}
```

Configure the key and relationships in EF Core if this entity is persisted. Use `IBaseEntityModel<TKey>` when framework-provided identity is needed.

### 5. `IBaseEntityModel<TKey>`

**Packages** `Sardanapal.Contract`, `Sardanapal.Domain` · **Namespaces** `Sardanapal.Contract.IModel`, `Sardanapal.Domain.Model`

Extends `IDomainModel` with a read/write `Id` of type `TKey`. The key must implement `IComparable<TKey>` and `IEquatable<TKey>`. The abstract `BaseEntityModel<TKey>` provides the implementation.

```csharp
using Sardanapal.Domain.Model;

public class Product : BaseEntityModel<int>
{
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}
```

Use this base with generic repositories and services that expect an entity identifier. Each entity can select its own key type, such as `int`, `long`, or `Guid`.

### 6. `IEntityModel<TKey, TUserKey>`

**Packages** `Sardanapal.Contract`, `Sardanapal.Domain` · **Namespaces** `Sardanapal.Contract.IModel`, `Sardanapal.Domain.Model`

Extends `IBaseEntityModel<TKey>` with creation and modification audit information. `TUserKey` is independently parameterized and supports comparison and equality.

| Property | Purpose |
| --- | --- |
| `CreateBy` | Identifier of the creating user. |
| `ModifiedBy` | Identifier of the last modifying user. |
| `CreatedOnUtc` | UTC creation timestamp. |
| `ModifiedOnUtc` | UTC last-modification timestamp. |

```csharp
using Sardanapal.Domain.Model;

public class Customer : EntityModel<int, Guid>
{
    public string Name { get; set; } = string.Empty;
}
```

`SardanapalUnitOfWork` fills timestamps when changes are saved. Override its `GetCurrentUserKey()` method to supply the authenticated user key of the appropriate type.

### 7. `ILogicalEntityModel`, `LogicalBaseEntityModel` and `LogicalEntityModel`

**Packages** `Sardanapal.Contract`, `Sardanapal.Domain` · **Namespaces** `Sardanapal.Contract.IModel`, `Sardanapal.Domain.Model`

`ILogicalEntityModel` extends `IDomainModel` with an `IsDeleted` property to support logical deletion. The following base classes combine the marker with identified or audited models.

```csharp
using Sardanapal.Domain.Model;

public class Tag : LogicalBaseEntityModel<int>
{
    public string Name { get; set; } = string.Empty;
}

public class Order : LogicalEntityModel<int, Guid>
{
    public decimal Total { get; set; }
}
```

Use `LogicalBaseEntityModel<TKey>` for identified entities and `LogicalEntityModel<TKey, TUserKey>` when audit properties are required. `SardanapalUnitOfWork` applies a global filter excluding deleted entities and changes tracked deletes into updates that set `IsDeleted` to true. To inspect deleted records intentionally, use EF Core's `IgnoreQueryFilters()` on the relevant query. Custom persistence implementations must implement the logical-delete behavior themselves.

#### Consistent entity models (optimistic concurrency)

**Packages:** `Sardanapal.Contract`, `Sardanapal.Domain`, `Sardanapal.Ef`

`IConsistentEntityModelBase` adds a `long Version` property to any domain model. Use one of the following opt-in abstract classes or implement the interface on an existing model:

| Abstract class | Includes |
| --- | --- |
| `ConsistentEntityModelBase<TKey>` | Identity and version |
| `ConsistentEntityModel<TKey, TUserKey>` | Identity, audit properties, and version |
| `ConsistentLogical<TKey>` | Identity, soft deletion, and version |
| `ConsistentLogicalEntityModel<TKey, TUserKey>` | Identity, audit properties, soft deletion, and version |

```csharp
using Sardanapal.Domain.Model;

public class Product : ConsistentLogicalEntityModel<int, Guid>
{
    public string Name { get; set; } = string.Empty;
}
```

`SardanapalUnitOfWork` configures `Version` as an application-managed EF Core concurrency token, initializes inserts to version `1`, and increments it from the original tracked value on every update, including soft deletion. EF includes the original version in its update and delete predicates. When the expected row no longer matches, the unit of work throws `Sardanapal.Share.Exceptions.DataConflictException`; `Response.Fill` and `FillAsync` translate it into `StatusCode.Conflict` (HTTP 409). Reload the entity before retrying instead of overwriting its original version.

For consistent entities, repositories load deletion targets with tracking enabled and call `Remove` or `RemoveRange`. EF Core retains the original version of any returned entity already in the change tracker. At save time, the database atomically evaluates both key and original version in the mutation predicate (for example, `DELETE FROM Product WHERE Id = @id AND Version = @originalVersion`). A zero-row mutation raises a conflict. Soft deletion uses an equivalent conditional update that also increments the version. A row absent from the deletion query is treated as not found for a single deletion and skipped for a range deletion. Transaction ownership is unchanged.

For existing database tables adopting this abstraction, create a migration adding the non-null `Version` column and initialize existing rows to `1`.

Concurrency protection applies to tracked writes through `SardanapalUnitOfWork`. Direct SQL or EF bulk updates, plain `DbContext` implementations, Redis, memory repositories, and stale client edits across separate requests are not automatically protected.

### 8. `GridVM`, `IGridSearchVM`, `GridSearchModelVM<TKey>` and `GridSearchModelVM<TKey, TSearchVM>`

**Package** `Sardanapal.ViewModel` · **Namespace** `Sardanapal.ViewModel.Models`

These types standardize requests and responses for grids, lists, and selection controls. `IGridSearchVM` describes common search and display metadata. `GridSearchModelVM<TKey>` is an abstract record that implements the interface and adds `LastIdentifier`. The concrete two-parameter model adds typed application filters in `Fields`.

| Search property | Purpose |
| --- | --- |
| `DynamicField` | General search keyword for application search logic. |
| `SortId` | Name of the sort property. |
| `SortAscending` | Sort direction, default `true`. |
| `PageIndex` | Zero-based page index. |
| `PageSize` | Items per page, default 25. |
| `TotalCount` | Count of matching records, typically populated before pagination. |
| `Columns` | Optional property names for dynamic column projection. |
| `Filter` | Optional advanced filter group of type `FilterGroupVM`. |
| `LastIdentifier` | Boundary key for identifier-based paging helpers. |
| `Fields` | Typed search criteria on the two-parameter model. |

`GridVM<TKey, T>` holds `List<T> List` and `IGridSearchVM SearchModel`.

```csharp
using Sardanapal.ViewModel.Models;

public class ProductSearchVM
{
    public string? Name { get; set; }
}

GridSearchModelVM<int, ProductSearchVM> search = new()
{
    Fields = new ProductSearchVM { Name = "Keyboard" },
    SortId = nameof(Product.Name),
    PageIndex = 0,
    PageSize = 20,
    Columns = new[] { nameof(ProductVM.Id), nameof(ProductVM.Name) }
};

GridVM<int, ProductVM> grid = new(search)
{
    List = new List<ProductVM>()
};
```

Apply the typed filters before counting and paging. The grid types carry metadata, while the service or query helpers execute the filtering. Grid search helpers can use a page size of zero to disable paging.

### 9. `IEnumerable` extension methods and helpers

**Packages** `Sardanapal.Share`, `Sardanapal.Service` · **Namespaces** `Sardanapal.Share.Extensions`, `Sardanapal.Service.Utilities`

Use these methods when the source data is already available in memory.

| Method | Behavior |
| --- | --- |
| `SearchDynamic(keyword)` | Searches public properties by converting values to strings and checking whether they contain the keyword. Properties marked `[NotMapped]` are excluded. |
| `DynamicSearch(keyword)` | Alternative entry point for the same dynamic-search pattern. |
| `Page(pageIndex, pageSize)` | Applies `Skip(pageIndex * pageSize)` followed by `Take(pageSize)`. |
| `SelectDynamicColumns(columns)` | Creates objects of the same type with the specified properties copied. A null or empty column list returns the original sequence. |
| `ApplyFilters(searchModel)` | Applies advanced filter groups and case-insensitive dynamic search over `[Filterable]` properties. |
| `Search(searchModel)` | Applies grid sorting and pagination, using `EntityOptions.OrderBy` as a fallback sort property. |
| `Page(pageIndex, pageSize, lastIdentifier)` | Filters `Id > lastIdentifier`, then applies ordinary paging. |

```csharp
using Sardanapal.Share.Extensions;
using Sardanapal.Service.Utilities;

IEnumerable<Product> filtered = products.Where(p => p.Price > 0);
filtered = filtered.SearchDynamic("Keyboard");
IEnumerable<Product> page = filtered.Search<int, Product>(search);

IEnumerable<ProductVM> output = page.Select(p => mapper.Map<ProductVM>(p))
    .SelectDynamicColumns(new[] { nameof(ProductVM.Id), nameof(ProductVM.Name) });
```

Dynamic search assumes property values can be converted to strings. Use it with suitable models and non-null searchable values. Dynamic column projection requires constructible types and writable selected properties. Apply domain-specific predicates before `Search`. When sorting by `Id`, the helper may also apply the `LastIdentifier` filter. Use ascending identifier order for forward cursor paging and page index zero when advancing a cursor.

### 10. `IQueryable` extension methods and helpers

**Packages** `Sardanapal.Share`, `Sardanapal.Ef` · **Namespaces** `Sardanapal.Share.Extensions`, `Sardanapal.Ef.Helper`

These operations compose expression trees so a query provider such as EF Core can translate them into database queries.

| Method | Behavior |
| --- | --- |
| `WhereOr(predicate)` | Combines the supplied predicate with the most recent `Queryable.Where` using OR. Adds a `Where` if none exists. |
| `SearchDynamic(keyword)` | Builds a dynamic string-contains search over public properties, excluding `[NotMapped]` properties. |
| `Page(pageIndex, pageSize)` | Applies offset pagination. |
| `ApplyFilters(searchModel)` | Builds query predicates from advanced filters and dynamic search over `[Filterable]` properties. |
| `Search(searchModel)` | Applies reflected property sorting, optional `EntityOptions.OrderBy` fallback, and grid paging. |
| `Page(pageIndex, pageSize, lastIdentifier)` | Applies `Id > lastIdentifier` followed by offset pagination. |
| `SelectDynamicColumns(columns)` | Builds a typed projection selecting the requested properties. |

```csharp
using Microsoft.EntityFrameworkCore;
using Sardanapal.Share.Extensions;
using Sardanapal.Ef.Helper;

IQueryable<Product> query = context.Set<Product>();
query = query.Where(p => p.Name.Contains("Keyboard"))
    .WhereOr(p => p.Name.Contains("Mouse"));

search.SortId = nameof(Product.Name);
List<Product> page = await query.Search<int, Product>(search).ToListAsync(ct);
```

Keep the query deferred until ready to execute. The database provider must support translating the expressions, especially property `ToString()` calls in dynamic search and comparisons in identifier paging. Ensure deterministic ordering for paging and apply domain filters and count before paging. Dynamic column projection requires a constructible type and writable selected properties.

### 11. `RetryHelper`

**Package** `Sardanapal.Share` · **Namespace** `Sardanapal.Share.Utilities`

Repeats an operation until its delegate returns `true` or the specified attempt limit is exhausted. The offset is expressed in seconds.

| Method | Delegate | Behavior |
| --- | --- | --- |
| `RetryUntilSuccess` | `Func<bool>` | Repeats until successful or canceled. |
| `RetryUntilSuccessAsync` | `Func<Task<bool>>` | Asynchronous delegate version. |
| `RetryUntil` | `Func<bool>` | Limited to the specified attempt count. |
| `RetryUntilAsync` | `Func<Task<bool>>` | Asynchronous delegate version with an attempt limit. |

All four return `Task`. Cancellation interrupts retry delays and propagates `OperationCanceledException`. Bounded methods throw the last exception if the final unsuccessful attempt throws. If unsuccessful attempts return false, bounded methods can complete normally without success, so track the delegate's outcome explicitly.

```csharp
using Sardanapal.Share.Utilities;

bool succeeded = false;
await RetryHelper.RetryUntilAsync(2, 3, async () =>
{
    succeeded = await TrySendAsync(ct);
    return succeeded;
}, ct);

if (succeeded)
{
    // Continue after a successful operation.
}
```

Use retries with operations that can safely be repeated. Wrap the helper in `Response.FillAsync` when it is part of a public service method, and pass a cancellation token to both the helper and underlying work.

### 12. Repository contracts (`IRepository` family)

**Packages** `Sardanapal.Contract`, `Sardanapal.Ef`, `Sardanapal.Service` · **Namespaces** `Sardanapal.Contract.IRepository`, `Sardanapal.Contract.IRepository.ICrud`, `Sardanapal.Ef.Repository`, `Sardanapal.Service.Repository`

Repository contracts define data-access operations independently of storage. The framework exposes `ICrudRepository<TKey, TModel>` and specialized interfaces in the `IRepository` namespace.

| Interface | Methods |
| --- | --- |
| `ICreateRepository<TKey, TModel>` | `Add`, `AddAsync` |
| `IReadRepository<TKey, TModel>` | `FetchById`, `FetchByIdAsync` |
| `IUpdateRepository<TKey, TModel>` | `Update`, `UpdateAsync` |
| `IDeleteRepository<TKey>` | `Delete`, `DeleteAsync`, `DeleteRange`, `DeleteRangeAsync` |
| `ICrudRepository<TKey, TModel>` | Combines the four contracts. |
| `IMemoryRepository<TKey, TModel>` | Extends CRUD with `FetchAll` and `FetchAllAsync` returning an enumerable. |
| `IEFCrudRepository<TKey, TModel>` | Combines CRUD with `FetchAll` and `FetchAllAsync` returning a deferred `IQueryable`. |

`TModel` must satisfy the domain-model and constructor constraints. The built-in EF and memory repository bases also require `IBaseEntityModel<TKey>`.

```csharp
using Sardanapal.Ef.Repository;

public class ProductRepository : EFRepositoryBase<AppDbContext, int, Product>
{
    public ProductRepository(AppDbContext context) : base(context)
    {
    }
}
```

Register the repository with dependency injection and inject it into a service. `EFRepositoryBase` stages changes in the underlying context, so save them via the database manager before treating them as persisted. Enumerate deferred EF queries while their context is alive. `MemoryRepositoryBase<TKey, TModel>` provides in-process storage.

### 13. `ISdUnitOfWork`

**Package** `Sardanapal.Ef` · **Namespace** `Sardanapal.Ef.UnitOfWork`

Defines the model-discovery and fluent-configuration hooks used by the EF unit of work.

- `GetDomainModels()` returns the participating domain model types.
- `ApplyFluentConfigs<T>(EntityTypeBuilder<T> entity)` applies fluent configuration for the specified `IDomainModel` class.

Implement these methods when creating a custom context that exposes the framework contract. Most applications can inherit `SardanapalUnitOfWork` and override individual hooks as needed. For models declared in a separate assembly, for example:

```csharp
public override Type[] GetDomainModels()
{
    return typeof(Product).Assembly.GetTypes()
        .Where(t => typeof(IDomainModel).IsAssignableFrom(t)
            && t.IsClass && !t.IsAbstract)
        .ToArray();
}
```

The interface concerns model configuration. Transaction and persistence operations are exposed through `IEFDatabaseManager`.

### 14. `SardanapalUnitOfWork`

**Package** `Sardanapal.Ef` · **Namespace** `Sardanapal.Ef.UnitOfWork`

This abstract `DbContext` implements `ISdUnitOfWork`. It registers concrete domain models discovered in the derived context's assembly, looks for fluent configuration in each model's assembly, applies soft-delete query filters, configures optimistic concurrency for consistent entities, and fills audit properties and versions when changes are saved.

```csharp
using Microsoft.EntityFrameworkCore;
using Sardanapal.Ef.UnitOfWork;

public class AppDbContext : SardanapalUnitOfWork
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Product> Products => Set<Product>();
}
```

Register the context using `AddDbContext<AppDbContext>` and configure your chosen EF provider in its options. To configure a discovered model, implement `FluentModelConfig<T>` in the same assembly as the entity with a public parameterless constructor.

```csharp
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sardanapal.Domain.Config;

public class ProductConfig : FluentModelConfig<Product>
{
    public override void OnModelBuild(EntityTypeBuilder<Product> entity)
    {
        entity.HasKey(p => p.Id);
        entity.Property(p => p.Name).HasMaxLength(200).IsRequired();
    }
}
```

Override the protected `GetCurrentUserKey()` method and return the authenticated user's key, or null when no user context is available. If model types live outside the context's assembly, override `GetDomainModels()` as shown above.

### 15. `IEFDatabaseManager`

**Package** `Sardanapal.Ef` · **Namespace** `Sardanapal.Ef.UnitOfWork`

Exposes transaction and saving operations independently of the concrete EF context. `EFDatabaseManager<TUnitOfWork>` implements it over the supplied context.

| Method | Purpose |
| --- | --- |
| `HasActiveTransaction` | Indicates whether the manager already has an active transaction. |
| `SaveChanges()` | Saves tracked changes synchronously. |
| `SaveChangesAsync(ct)` | Saves tracked changes asynchronously. |
| `CreatTransaction()` | Starts a database transaction. |
| `CreatTransactionAsync(ct)` | Starts a database transaction asynchronously. |

Register the manager and repository using the same scoped `AppDbContext` instance.

```csharp
services.AddScoped<IEFDatabaseManager, EFDatabaseManager<AppDbContext>>();
services.AddScoped<ProductRepository>();
```

```csharp
await using (var transaction = await dbManager.CreatTransactionAsync(ct))
{
    await repository.AddAsync(product, ct);
    await dbManager.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
}
```

Dispose transactions after use. Commit only after all related changes have been saved successfully. The database provider must support transactions for this pattern.

### 16. `ICrudService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>`

**Package** `Sardanapal.Contract` · **Namespace** `Sardanapal.Contract.IService`

Combines create, read, update, and delete service contracts. Public methods return asynchronous `IResponse<T>` results, and every method accepts an optional cancellation token.

| Method | Response payload |
| --- | --- |
| `Add(model)` | Created entity identifier (`TKey`) |
| `Get(id)` | Details view model (`TVM`) |
| `GetAll<T>(searchModel)` | `GridVM<TKey, T>` |
| `GetEditable(id)` | Editable view model (`TEditableVM`) |
| `Edit(id, model)` | Boolean operation result |
| `Delete(id)` | Boolean operation result |

The view model parameters are reference types with public parameterless constructors. `GetAll<T>` permits a separate list projection. Define an application service contract or inject the generic interface directly.

```csharp
using Sardanapal.Contract.IService;

public interface IProductService : ICrudService<
    int, ProductSearchVM, ProductVM, NewProductVM, EditableProductVM>
{
}
```

```csharp
IResponse<int> created = await service.Add(newProduct, ct);
if (created.IsSuccess)
{
    IResponse<ProductVM> details = await service.Get(created.Data, ct);
}
```

Implement the contract directly for custom business logic or derive from a framework base. `CrudServiceBase` provides shared CRUD behavior and requires `GetAll<T>` and `ServiceName` implementations. `EFCrudServiceBase` provides EF-specific persistence and querying. `MemoryCrudServiceBase` handles enumerable sources. Configure AutoMapper for entity and view model conversions used by the selected base.

### 17. `IPanelService<TKey, TSearchVM, TVM, TNewVM, TEditableVM>`

**Package** `Sardanapal.Contract` · **Namespace** `Sardanapal.Contract.IService`

Extends `ICrudService` with common administrative-panel operations such as selection lists, title resolution, and Excel export.

| Method | Result |
| --- | --- |
| `GetDictionary(searchModel)` | `IResponse<GridVM<TKey, SelectOptionVM<TKey, object>>>` for selection controls. |
| `ResolveTitle(id)` | `IResponse<string>` containing the configured entity title. |
| `GetExcel<T>(searchModel)` | `IResponse<byte[]>` containing spreadsheet data. |

Introduced in version 1.2.0, `ResolveTitle` loads an entity by key and reads the property specified by `EntityOptions.Title`. The shared `EntityTitle.TryRead<TEntity>(entity, out title, out error)` helper performs the property lookup and conversion. A missing entity produces `NotExists`, invalid title configuration produces `Failed`, and a null property value resolves to an empty title. The built-in panel, EF, memory, cached, and Redis service implementations provide title resolution.

```csharp
using Sardanapal.Domain.Attributes;
using Sardanapal.Domain.Model;

[EntityOptions(Title = nameof(Name), OrderBy = nameof(Name))]
public class Product : BaseEntityModel<int>
{
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}
```

```csharp
IResponse<string> title = await panel.ResolveTitle(10, ct);
var options = await panel.GetDictionary(search, ct);
IResponse<byte[]> export = await panel.GetExcel<ProductVM>(search, ct);
```

Register AutoMapper mappings to your entity's list/detail models and `SelectOptionVM<TKey, object>`. `PanelServiceBase`, `EFPanelServiceBase`, and `MemoryPanelServiceBase` supply reusable panel behavior. The built-in panel bases request all matching records for Excel export by disabling pagination and respect selected columns.

### 18. `MemoryCrudServiceBase` and `MemoryPanelServiceBase`

**Package** `Sardanapal.Service` · **Namespace** `Sardanapal.Service`

These abstract bases implement CRUD and panel operations over `IMemoryRepository<TKey, TEntity>`. They work with `IEnumerable<TEntity>` sources and support typed search, pagination, AutoMapper mapping, and dynamic columns. The panel base adds dictionary creation, title resolution, and Excel export.

```csharp
using AutoMapper;
using Microsoft.Extensions.Logging;
using Sardanapal.Service;
using Sardanapal.Service.Repository;

public class ProductMemoryRepository : MemoryRepositoryBase<int, Product>
{
}

public class ProductMemoryPanel : MemoryPanelServiceBase<
    ProductMemoryRepository, int, Product, ProductSearchVM,
    ProductVM, NewProductVM, EditableProductVM>
{
    public ProductMemoryPanel(ProductMemoryRepository repository,
        IMapper mapper, ILogger<ProductMemoryPanel> logger)
        : base(repository, mapper, logger)
    {
    }

    protected override string ServiceName => nameof(ProductMemoryPanel);

    protected override IEnumerable<Product> Search(
        IEnumerable<Product> entities, ProductSearchVM searchVM)
    {
        if (!string.IsNullOrWhiteSpace(searchVM.Name))
        {
            return entities.Where(p => p.Name.Contains(searchVM.Name));
        }

        return entities;
    }
}
```

Use `MemoryCrudServiceBase` with the same type parameters and overrides when only CRUD is needed. Register the memory repository with the appropriate data lifetime. For shared application state, register one singleton instance. Configure AutoMapper for the entity, new, editable, and output view models. `MemoryRepositoryBase` stores entities in a `ConcurrentDictionary` and uses their existing `Id` values, so assign unique identifiers before adding them. Its records are held in process memory.

```csharp
services.AddSingleton<ProductMemoryRepository>();
services.AddScoped<ProductMemoryPanel>();
```

### 19. `RetryCrudServiceBase`

**Package** `Sardanapal.Service` · **Namespace** `Sardanapal.Service`

Extends `CrudServiceBase` and adds retry behavior to `Add`, `Edit`, and `Delete` using `RetryHelper`. Read operations are inherited. The generic parameter order is `TRepository`, `TKey`, `TEntity`, `TListItemVM`, `TSearchVM`, `TVM`, `TNewVM`, and `TEditableVM`.

Pass a repository implementing `ICrudRepository<TKey, TEntity>`, an AutoMapper mapper, a logger, and optional `IConfiguration` to the base constructor. Implement `ServiceName` and `GetAll<T>` as required by the CRUD base.

```csharp
public abstract class RetryingProductService : RetryCrudServiceBase<
    ProductRepository, int, Product, ProductVM, ProductSearchVM,
    ProductVM, NewProductVM, EditableProductVM>
{
    protected RetryingProductService(ProductRepository repository,
        IMapper mapper, ILogger logger, IConfiguration configuration)
        : base(repository, mapper, logger, configuration)
    {
    }

    protected override string ServiceName => nameof(RetryingProductService);
}
```

Configure attempt count and delay in seconds through `appsettings.json`.

```json
{
  "Sardanapal": {
    "Retry": {
      "MaxRetries": 3,
      "SecondsBetweenRetries": 2
    }
  }
}
```

Defaults are three attempts and two seconds between attempts. Customize them through configuration or override `MaxRetries` and `SecondsBetweenRetries`. Complete `GetAll<T>` in the concrete service and call the usual CRUD methods. Ensure repeated writes are safe and that your repository handles persistence correctly. The retry base performs repository calls and relies on the repository or consuming application to save EF changes.

### 20. `CachablePanelServiceBase`

**Package** `Sardanapal.Service` · **Namespace** `Sardanapal.Service`

Extends `PanelServiceBase` with a second repository used as a cache. Its generic parameters are `TRepository`, `TCacheRepository`, `TKey`, `TEntity`, `TSearchVM`, `TVM`, `TNewVM`, and `TEditableVM`. Both repositories implement `ICrudRepository<TKey, TEntity>`.

- `Get`, `GetEditable`, and `ResolveTitle` read the cache repository first and fall back to the primary repository on a miss.
- `Add`, `Edit`, and `Delete` perform the corresponding operations on both repositories.
- `GetAll<T>` and `GetDictionary` remain implementation hooks for the derived class.

```csharp
public abstract class CachedProductPanel : CachablePanelServiceBase<
    ProductRepository, ProductCacheRepository, int, Product,
    ProductSearchVM, ProductVM, NewProductVM, EditableProductVM>
{
    protected CachedProductPanel(ProductRepository repository,
        IMapper mapper, ProductCacheRepository cache, ILogger logger)
        : base(repository, mapper, cache, logger)
    {
    }

    protected override string ServiceName => nameof(CachedProductPanel);
}
```

Complete the remaining abstract methods in the concrete panel. `ProductCacheRepository` is an application-defined repository satisfying the indicated CRUD contract. Register both repositories and all required mappings. A cache miss falls back to the primary store without automatic cache population. The repositories are written sequentially, so arrange persistence, cache expiration and consistency according to application requirements.

### 21. `RequestService<TUserKey>`

**Packages** `Sardanapal.Http.Service`, `Sardanapal.Contract` · **Namespaces** `Sardanapal.Http.Service.Services`, `Sardanapal.Contract.IService`

This abstract implementation of `IRequestService<TUserKey>` provides a common abstraction for request-related information. Its constructor accepts `IHttpContextAccessor` and a logger and initializes `IP` from the connection's remote address, using an empty string when unavailable.

Implement `GetUserId` and `GetUserIdAsync` to resolve the application's user identifier. For example, an application using GUID identifiers can resolve an authenticated claim.

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Sardanapal.Http.Service.Services;
using Sardanapal.ViewModel.Response;

public class CurrentRequestService : RequestService<Guid>
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentRequestService(IHttpContextAccessor accessor,
        ILogger<CurrentRequestService> logger) : base(accessor, logger)
    {
        _accessor = accessor;
    }

    public override IResponse<Guid> GetUserId(CancellationToken ct = default)
    {
        IResponse<Guid> result = new Response<Guid>(
            nameof(CurrentRequestService), OperationType.Fetch, _logger);
        return result.Fill(() =>
        {
            ct.ThrowIfCancellationRequested();
            var user = _accessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated == true &&
                Guid.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out Guid id))
            {
                result.Set(StatusCode.Succeeded, id);
            }
            else
            {
                result.Set(StatusCode.Forbidden, Guid.Empty);
            }
        });
    }

    public override Task<IResponse<Guid>> GetUserIdAsync(CancellationToken ct = default)
    {
        return Task.FromResult(GetUserId(ct));
    }
}
```

```csharp
services.AddHttpContextAccessor();
services.AddScoped<IRequestService<Guid>, CurrentRequestService>();
```

Use the service in business logic or to resolve the user key for audit fields. Adapt the claim and key parsing to your authentication configuration.

### 22. `ValidationService`

**Package** `Sardanapal.Validation` · **Namespace** `Sardanapal.Validation.Service`

Implements `IValidationService` and integrates FluentValidation with application services and HTTP action validation. It resolves validators for supplied parameter types through `IServiceProvider`, executes them asynchronously, examines eligible nested public class-valued members, and collects validation error messages.

Register a validator and a scoped validation service. The package's `AddFromAssemblyContaining<T>()` extension registers FluentValidation validators from an assembly.

```csharp
using FluentValidation;
using Sardanapal.Contract.IService;
using Sardanapal.Validation;
using Sardanapal.Validation.Service;

public class NewProductValidator : AbstractValidator<NewProductVM>
{
    public NewProductValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}
```

```csharp
services.AddFromAssemblyContaining<NewProductValidator>();
services.AddScoped<IValidationService, ValidationService>();
```

```csharp
await validation.ValidateParams(
    new[] { typeof(NewProductVM) }, new object[] { newProduct }, ct);

if (!validation.IsValid)
{
    string message = string.Join(Environment.NewLine, validation.Messages);
}
```

The service tracks `IsProceeded`, `IsValid`, and `Messages`. It performs validation once per instance, so scope it to a request or validation operation. Pass matching arrays of parameter types and non-null argument values. Define FluentValidation rules for application-specific constraints and nested models.

### 23. `SdValidation`

**Package** `Sardanapal.Validation` · **Namespace** `Sardanapal.Validation.Http`

An ASP.NET Core MVC action filter attribute that applies `IValidationService` to action arguments, excluding cancellation tokens. If validation fails, it sets a bad-request result with a `Response<object>`, status `Exception`, and validation messages in `UserMessage`. Exceptions during the validation process result in HTTP 400.

Register validators and the validation service as described above, then apply the attribute to a controller or its actions.

```csharp
using Microsoft.AspNetCore.Mvc;
using Sardanapal.Validation.Http;

[HttpPost]
[SdValidation]
public async Task<IActionResult> Create(NewProductVM model, CancellationToken ct)
{
    IResponse<int> result = await _productService.Add(model, ct);
    return Ok(result);
}
```

The attribute resolves the registered validation service from request services. It shares the instance's validation state throughout the request.

### 24. `SdHandleExceptionMiddlwere`

**Package** `Sardanapal.Http.Service` · **Namespace** `Sardanapal.Http.Service.Middlewares`

An ASP.NET Core middleware that catches otherwise unhandled request-pipeline exceptions. It logs the exception and writes an HTTP 500 JSON response containing `Response<object>` with `StatusCode.Exception` and a localized internal-error user message. A `DataConflictException` produces HTTP 409 with `StatusCode.Conflict` and a localized conflict message instead. Exceptions also populate developer diagnostics. Client-aborted cancellation is logged as a warning. If a response has already started, the middleware throws an exception because it cannot replace the response.

Register it early enough to wrap middleware and endpoints whose exceptions you want handled.

```csharp
using Sardanapal.Http.Service.Middlewares;

app.UseMiddleware<SdHandleExceptionMiddlwere>();
```

The generated JSON uses web serializer defaults. Since exception details are included, configure your application's production error-exposure policy appropriately when using this middleware for external clients.

### 25. `SdLoggingMiddlwere`

**Package** `Sardanapal.Http.Service` · **Namespace** `Sardanapal.Http.Service.Middlewares`

An ASP.NET Core middleware that logs the beginning and completion of an HTTP request with `ILogger`. It records the request method, URL, and query string at the beginning, followed by method, path, returned HTTP status, and elapsed time in milliseconds at completion. Completion logging occurs in a `finally` block.

Register it before the exception-handling middleware to measure the entire request and record the handled error status.

```csharp
using Sardanapal.Http.Service.Middlewares;

app.UseMiddleware<SdLoggingMiddlwere>();
app.UseMiddleware<SdHandleExceptionMiddlwere>();
app.MapControllers();
```

Choose the log level and logging providers through standard ASP.NET Core logging configuration. Avoid placing sensitive values in URLs or query strings, as those values are included in the initial request log.

## Advanced filtering

**Package** `Sardanapal.Share` · **Namespace** `Sardanapal.Share.Filters`

Advanced filtering uses `FilterClauseVM` with `Field`, `Operator`, `Value`, and optional `UpperValue` (for `Between`). `FilterGroupVM` combines clauses and nested groups with `FilterLogic.And` or `FilterLogic.Or`; set `Negate` for NOT. Supported operators include `Equals`, `NotEquals`, `Contains`, `NotContains`, `StartsWith`, `EndsWith`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, `LessThanOrEqual`, `Between`, `In`, `IsEmpty`, and `IsNotEmpty`.

Mark entity properties intended for filtering with `[Filterable]`. For example, annotate `Product.Name` and `Product.Price`, then configure a grid request:

```csharp
using Sardanapal.Share.Filters;

search.DynamicField = "keyboard";
search.Filter = new FilterGroupVM
{
    Logic = FilterLogic.And,
    Clauses = new List<FilterClauseVM>
    {
        new FilterClauseVM
        {
            Field = nameof(Product.Price),
            Operator = FilterOperator.GreaterThanOrEqual,
            Value = 50m
        }
    }
};
```

`FilterExpressionBuilder.Build<TEntity>(search.Filter)` generates an expression for the advanced filter. `BuildDynamicSearch<TEntity>(search.DynamicField)` searches marked string properties case-insensitively. Missing, invalid, or disallowed fields can result in `FilterExpressionException`. The built-in EF and memory CRUD and panel services apply filters before counting and paging. To apply the filters manually, call the appropriate helper for your collection type.

```csharp
var filtered = query.ApplyFilters<int, Product>(search);
var page = filtered.Search<int, Product>(search);
```

For EF queries using the case-insensitive string operators, register the translator when configuring the context options.

```csharp
using Sardanapal.Ef.Translation;

options.UseSdStringComparisonTranslator();
```

## HTTP response status mapping

**Package** `Sardanapal.Http.Service` · **Namespace** `Sardanapal.Http.Service`

Register the global MVC result filter to translate `IResponse.StatusCode` into the default HTTP response status automatically.

```csharp
using Sardanapal.Http.Service;

builder.Services.AddControllers().AddSardanapalResponseStatusMapping();
```

| Application status | HTTP status |
| --- | ---: |
| `Succeeded` | 200 |
| `Failed`, `Canceled` | 400 |
| `Forbidden` | 403 |
| `NotExists` | 404 |
| `Duplicate`, `Conflict` | 409 |
| `Exception` | 500 |

Return the response as an action result without explicitly setting the HTTP status, for example `return new ObjectResult(result);`. The filter handles `ObjectResult` and `JsonResult` containing `IResponse` and honors explicit HTTP statuses. Add `[SkipResponseStatusMapping]` from `Sardanapal.Http.Service.Filters` to opt out for a controller or action.

## Entity state machines

Use `StateMachineHandlerBase<TEntity, TState>` from `Sardanapal.Domain.StateMachine` with an enum for the entity's states. A derived handler defines the allowed source and destination pairs, supplies any guards, and delegates state reads and writes to the entity. Represent an entity that has yet to be initialized with a nullable state. Define its initial states and the condition for each in an entity getter or method.

For an invoice, `Draft` is eligible for ordinary creation. The [Invoice fixture](Tests/Sardanapal.Domain.Tests/Unit/StateMachineHandlerTests.cs) also allows `ImportedDraft` when its import condition passes. `GetAvailableInitialStatesAsync` lists those choices. `InitializeAsync` uses the sole eligible state when the caller omits a choice. If several are eligible, the caller passes the desired state. The handler checks eligibility again at initialization.

`GetAvailableStatesAsync` lists the next states allowed by the current state and guards. In the example, a draft with at least one line item can move to `Finalized`, and the invoice rejects edits from then on. Both availability queries are read-only. `InitializeAsync` and `TransitionAsync` return a `TransitionStatus` indicating whether the requested change was applied or why it was rejected.

The calling application opens a transaction before loading the invoice and commits after saving. Both operations run `BeforeTransitionAsync` before assigning the state and `AfterTransitionAsync` after assigning it in memory. Initialization has no source state. Keep related writes inside the same transaction and publish external notifications after commit. If a hook or save fails, roll back and discard or reload the invoice instance. The [SQLite tests](Tests/Sardanapal.Ef.Tests/Integration/StateMachineTransactionTests.cs) show the caller's transaction and concurrency checks.

The calling service can subscribe to `BeforeTransition` and `AfterTransition` on the handler instance it uses. Each event runs after the corresponding virtual hook and awaits subscribers in subscription order. Both events carry the transition context and cancellation token. They run for initialization and later transitions, and subscriber failures propagate to the caller so the transaction can roll back. Unsubscribe when the handler outlives the subscribing service.

### EF CRUD and panel services

Register your concrete handler with dependency injection and inject `IStateMachineHandler<TEntity, TState>` into the service. The interface exposes state queries, initialization, transitions, edit and delete checks, and both transition events.

```csharp
services.AddScoped<IStateMachineHandler<Invoice, InvoiceState>, InvoiceHandler>();
```

Implement `IStatableEntity<TState>` on the entity and derive your service from `EFStatableCrudServiceBase` or `EFStatablePanelServiceBase`. The bases keep the existing CRUD and panel interfaces and accept the entity's state machine in their constructor. Override `CanEditAsync` on the state machine to allow edits in the intended states. The services check that policy before mapping an edit and reject an edit that would modify the stored state without saving it. Plain EF CRUD/panel services deny edits and deletes for statable entities by default; use the statable variants. Use `ChangeState(id, state, ct)` for state transitions instead. An entity can implement the interface setter explicitly to keep its public state setter private.

Use `Add(model, ct)` to let the handler select the sole eligible initial state. If several states qualify, `Add` throws `InitialStateSelectionRequiredException<TState>` with the eligible states. Pass the caller's choice to `Add(model, initialState, ct)`. Both overloads use the handler's `GetInitialStates` rules through `InitializeAsync`. An ineligible choice returns a failed response. The service initializes and saves the entity in one transaction. If the caller already opened a transaction, the caller remains responsible for committing or rolling it back.

`ChangeState(id, state, ct)` runs the handler transition and its hooks inside an EF transaction and saves before committing. A disallowed transition returns `Forbidden`; a missing entity returns `NotExists`. `ChangeState` explicitly tracks the entity even if the context defaults to `NoTracking`. The service opens and commits its own transaction unless a caller transaction already exists. An uncommitted owned transaction is rolled back on disposal. When a caller transaction exists, the caller owns the commit or rollback. Do not perform irreversible external work inside hooks. Use concurrency tokens on workflow entities when simultaneous edits, deletes, or transitions are possible.

All framework CRUD/panel service variants expose `CanDelete(id, ct)`. A successful response contains the policy decision (`true` or `false`); missing entities return `NotExists`. `Delete` checks this decision before performing a write and returns `Forbidden` for a denied deletion. Override `CanDeleteEntityAsync` in ordinary services to restrict deletion (default allows it). For statable EF services, deletion is allowed by default; override `CanDeleteAsync` in the state machine handler to restrict it. Guards should be side-effect free.

For generic CRUD, retry, memory and cached panel services, repositories with custom deletion policies must implement `IRepositoryWriteScope` to make the policy read and mutation one protected operation. The scope must serialize conflicting writes or reject them at commit, including writes to any data used by the policy. Without a scope, an allowed custom policy returns `Failed` rather than deleting with a stale decision; services with no overridden deletion policy retain ordinary repository deletion. `MemoryRepositoryBase` supplies an in-process scope, shared by repositories using the same backing dictionary. Framework edits of shared in-memory entities participate in that scope. Code that modifies a returned mutable entity directly must also run under the same scope; unrelated stores, direct mutations outside the scope and external writers are not protected by an in-process lock. Persistent repository implementations must supply their own provider-owned transaction or concurrency boundary, or override the service operation with an equivalent atomic check and write.

Cached panel deletion invalidates the cache entry before deleting the authoritative record, inside its repository write scope when available. An already missing cache entry is harmless; other invalidation errors abort deletion. If the authoritative delete fails afterward, a cache miss safely falls back to the authoritative repository. Cached panel add/edit operations share the same source scope, and reads do not populate the cache; external cache writers must respect the same ordering. This does not pretend a distributed transaction exists across independent stores.

EF deletion evaluates the policy and saves changes without opening, validating the isolation of, or committing an explicit transaction. For entities implementing `IConsistentEntityModelBase`, the unit of work deletes or soft-deletes using the original tracked version as an atomic SQL predicate. A concurrent modification after that version was tracked returns `Conflict`. The non-tracking `CanDelete` query does not itself establish a tracked version; callers needing to protect the policy's snapshot or related data must choose an appropriate concurrency boundary. Database constraints and concurrency tokens remain necessary for integrity across independent writers.

**Caller-owned unit of work:** Check `IResponse.IsSuccess` before continuing. A failed operation may leave pending changes in the EF ChangeTracker even if its database transaction rolled back. Services do not restore the tracker or roll back the caller's transaction. On failure, stop the write sequence and roll back/dispose the caller's transaction and DbContext as applicable. If intentionally continuing with the same DbContext, the caller is responsible for recovering its tracked changes. Use an outer transaction for operations that need to succeed or fail together.

`CacheService` checks virtual `Get` visibility and the deletion policy, then compares the exact Redis hash field value and deletes it in one Lua script. A changed value returns `Failed` (retry the operation); a disappeared value returns `NotExists`. Redis credentials need permission for scripting (`EVAL`/`EVALSHA`). Policies based on external state not represented by the checked field require an application-level concurrency boundary.

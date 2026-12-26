# Sardanapal Core Agent Guidelines

## Solution overview

Sardanapal Core is a reusable .NET 8 framework for building business applications. It is distributed as a collection of NuGet packages that provide shared abstractions, utilities, and infrastructure for consuming applications.

### Architecture

- `Sardanapal.Share` provides shared utilities, extensions, and types and references `Sardanapal.Localization` for localized messages.
- `Sardanapal.Localization` provides localized messages.
- `Sardanapal.ViewModel` defines the request-response protocol and view models.
- `Sardanapal.Contract` defines the framework's core model, repository, and service contracts.
- `Sardanapal.Domain` provides entity models and domain attributes.
- `Sardanapal.Service` provides reusable business service implementations and CRUD abstractions.
- `Sardanapal.Ef` provides Entity Framework repositories, services, and unit-of-work implementations.
- `Sardanapal.Http.Service`, `Sardanapal.RabbitMQ`, `Sardanapal.RedisCache`, and `Sardanapal.Validation` provide integrations for HTTP, messaging, caching, and validation.

Dependencies flow from concrete implementations toward shared abstractions. Each project is packaged independently, with package versions managed centrally.

### Application flows

- Consumers invoke public service methods through the framework's service abstractions.
- Services execute business logic, perform validation as applicable, and use repositories and units of work for data access.
- Entities and view models are mapped between the persistence and service layers as needed.
- Services return results through `IResponse` and its generic variants, carrying operation status, operation type, developer messages, user messages, and response data.
- The response framework provides common cancellation and exception handling to keep service behavior consistent across consuming applications.

## Rules

These rules apply when working on Sardanapal Core and, where specified, on solutions that consume its NuGet packages.

1. Never create a Git commit without explicit permission from the user.
2. If the user does not provide a commit message, read the last four commit messages and write a message that follows their style and conventions.
3. Never reinvent the wheel. Before implementing any logic, check whether an existing implementation can be reused.
4. All services implemented in Sardanapal Core or in solutions consuming its NuGet packages must return `IResponse` or an appropriate generic variant from their exposed public methods, except in exceptional cases.
5. When working on a solution that consumes Sardanapal Core NuGet packages, consult the Sardanapal Core `README.md` for existing tools and features before implementing them. If the required functionality is not available, implement it in the consuming solution as needed.
6. When working on a bug or feature in Sardanapal Core, record any unrelated bug or issue discovered in the code in `issues.csv`. Use the columns `ID`, `Title`, `Description`, and `Location`. Assign each new row an incrementing numeric ID.
7. When working on a solution that consumes Sardanapal Core NuGet packages, record any required tool or feature that is missing from the framework in `requests.csv`. Use the columns `ID`, `Title`, and `Description`. Assign each new row an incrementing numeric ID.
8. When creating a Git branch, use the format `<git-username>/<feature-or-hotfix>/<title>`. Use the configured Git username rather than the email address, and select `feature` or `hotfix` according to the purpose of the branch.
9. Run the test suite before committing. If any test fails, resolve the failure before committing.

## Build and verification

Run these commands from the solution root.

```bash
# Restore the solution
dotnet restore "Sardanapal Core.sln"

# Build the solution
dotnet build "Sardanapal Core.sln" -c release

# Build a single project
dotnet build Src/Sardanapal.Service -c release

# Run the tests
dotnet test "Sardanapal Core.sln" -c release

# Apply .editorconfig formatting before submitting changes
dotnet format "Sardanapal Core.sln"
```

## C# coding style

Follow the rules in `Src/.editorconfig`.

- Private fields must use `_camelCase`. The naming rule has error severity and can fail the build.
- Prefer explicit types over `var`.
- Avoid qualifying members with `this.`.
- Use Allman braces, with opening braces on their own lines.
- Use block-scoped namespaces.
- Use the following modifier order: `public`, `private`, `protected`, `internal`, `static`, `extern`, `new`, `virtual`, `abstract`, `sealed`, `override`, `readonly`, `unsafe`, `volatile`, `async`.
- Always specify accessibility modifiers.
- Single-line properties, indexers, and accessors may be expression-bodied. Methods, constructors, and operators must use block bodies.
- Use four-space indentation, CRLF line endings, UTF-8 encoding, no trailing whitespace, and a final newline.
- Use the configured latest C# language version. Prefer pattern matching, throw expressions, simple `using` declarations, and braces.

## Project and package management

- All projects target `net8.0`, configured centrally in `Directory.Build.props`.
- Nullable reference types and implicit usings are enabled globally.
- Central Package Management is enabled. Declare external package versions in `Directory.Packages.props` with `<PackageVersion>` and use versionless `<PackageReference>` entries in project files.

### Adding a new package or project

1. Create a project folder under `Src/` and an SDK-style `.csproj` consistent with the existing projects.
2. Add the project to `Sardanapal Core.sln`.
3. Add its path to `projects_path` in `Build.json`. List dependencies before their dependent projects so the publishing pipeline runs in dependency order.
4. Declare external package dependencies and their versions in `Directory.Packages.props`.
5. Keep project references directed toward shared abstractions and dependencies. Lower-level packages must not reference higher-level implementations.

## CI/CD and NuGet publishing

Every source project is independently packaged as a NuGet package through `GeneratePackageOnBuild` in `Directory.Build.props`.

The GitHub Actions workflow at `.github/workflows/dotnet.yml` runs the Go release orchestrator (`go run SDBuild.go`) on pushes to `master`. `SDBuild.go` reads `Build.json` and executes the following commands for each configured project, in order.

1. `dotnet clean`
2. `dotnet restore`
3. `dotnet build -c release -p:Version=<version>`
4. `dotnet nuget push`

Packages are published to `https://nuget.pkg.github.com/harpm/index.json` using the `GITHUBTOKEN` CI secret. Never commit tokens or local NuGet configurations.

Do not run `SDBuild.go` locally. Its publishing step uses CI-specific runner paths.

## Wire protocol stability

`StatusCode` and `OperationType` are byte enums defined in `ResponseTypes.cs`. Their values are part of the request-response wire protocol. Preserve existing numeric values and their meanings to maintain compatibility with consuming applications.

## Repository-specific notes

- `Build.json` uses lowercase keys (`version`, `projects_path`, `nuget_provider`), while the Go configuration struct in `SDBuild.go` uses PascalCase. Go's `encoding/json` matches the keys case-insensitively, so this is intentional.
- The `bin/` and `obj/` directories are generated build outputs and are gitignored. Do not edit their contents directly.
- The release branch that triggers CI is `master`.

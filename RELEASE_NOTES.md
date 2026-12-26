# Release notes

All notable changes to this project are documented in this file.

This changelog follows Keep a Changelog conventions and semantic versioning.

## [Unreleased]

### Added

- Auto-discover OData routes from `ODataOptions.RouteComponents` when `AddSwaggerGenForOData()` is called without explicit `AddDocument(...)` calls.
- Added unified fluent configuration properties on `ODataSwaggerGenOptions`: `EnableDocumentCaching`, `GenerateAdditionalODataPaths`, `MergeNonODataEndpoints`, `UseComponentQueryParameters`, `ConfigureOpenApiConvertSettings`, and `IncludeXmlComments(string)`.
- Added per-endpoint `[EnableQuery]` reflection so each operation documents only the query options allowed by its action (with `MaxTop` clamped to the stricter of `[EnableQuery]` and global settings).
- Added EDM-derived query parameter examples (`DeriveExamplesFromEdm`, default `true`) built from real entity property names and types instead of placeholder values.
- Added ASP.NET Core controller metadata enrichment (`ODataEndpointMetadataEnricher`) for `[Authorize]`, `[AllowAnonymous]`, XML doc comments (`<summary>`, `<remarks>`), `[Obsolete]`, `[Tags]`, `[ProducesResponseType]`, and `ILogger` diagnostics when OData routes have no matching controller action.
- Added `MergeNonODataEndpoints` to combine OData and standard REST endpoints into one OpenAPI document (`NonODataDocumentMerger`).
- Added `UseComponentQueryParameters` to hoist reusable OData query parameters into `components.parameters` with `$ref` links.
- Added multi-targeting for `net8.0;net9.0;net10.0` with conditional `Swashbuckle.AspNetCore.SwaggerGen` versions (`10.3.0` on `net8.0` and `net9.0`, `11.0.1` on `net10.0`).
- Added `SwaggerODataGeneratorOptions` controls (`EnableDocumentCaching`, `GenerateAdditionalODataPaths`, `ConfigureOpenApiConvertSettings`, `XmlDocumentationPaths`).
- Added thread-safe OpenAPI document caching with `EndpointDataSource` change-token invalidation.
- Added execution of registered Swashbuckle sync and async `IDocumentFilter` instances plus hybrid fallback to Swashbuckle's `SwaggerGenerator` for non-OData Swagger documents.
- Added code coverage collection (`Microsoft.Testing.Extensions.CodeCoverage`) with an 80 percent line-coverage gate in CI.
- Added `Examples/ValidationHarness` to the solution and CI build.

### Changed

- Stopped writing `schema.Default` onto optional OData query parameters (`$top`, `$count`, `$format`) so Swagger UI "Try it out" sends clean default requests without triggering 400 errors.
- Changed `FilterExample`, `SelectExample`, `ExpandExample`, and `OrderByExample` defaults on `ODataQueryOptionsSettings` to `null` so EDM-derived examples apply unless overridden.
- Restructured repository documentation into `README.md`, `docs/configuration.md`, `docs/how-to.md`, and `docs/architecture.md`, and removed redundant `DOCUMENTATION.md`, `ENHANCED_FEATURES.md`, and dated validation reports.
- Minimized direct library dependencies to four packages: `Microsoft.AspNetCore.OData` (`9.7.1`), `Microsoft.OpenApi.OData` (`3.2.1`), `Microsoft.OpenApi` (`3.11.1`), and `Swashbuckle.AspNetCore.SwaggerGen` (`10.3.0` on `net8.0` and `net9.0`; `11.0.1` on `net10.0`). Removed redundant direct pins (`Microsoft.OData.Core`, `Microsoft.OData.Edm`, `Swashbuckle.AspNetCore.Swagger`) and `Microsoft.SourceLink.GitHub`.
- Scoped `MinVer` (`8.0.0`) to `Source/Directory.Build.props` so tests and samples do not pull versioning packages.
- Pruned unused and redundant packages from tests (`Moq`, `Microsoft.OData.ModelBuilder`, `MSTest.Analyzers`, and dead analyzer or coverage `Update` entries) and updated sample apps to `Swashbuckle.AspNetCore.SwaggerUI` `11.0.1`.
- Modernized `Examples/SimpleOdataApi` to minimal hosting with `AddSwaggerGenForOData()`.
- Replaced Cake, Husky, and CSharpier local tool dependencies (`build.cake`, `dotnet-tools.json`, `.husky/`) with direct `dotnet build`, `dotnet test`, and `dotnet pack` commands.
- Removed unused root `release-drafter.yml` and stale solution entries (`appveyor.yml`, `azure-pipelines.yml`, duplicate `.github` folder).
- Removed `TreatWarningsAsErrors=False` overrides so the root `TreatWarningsAsErrors=true` gate applies to Source, Tests, and samples.
- Fixed machine-specific absolute paths in `Examples/SimpleOdataApi`.
- Documented the public strong-name key (`Key.snk`) rationale for OSS signing.

### Fixed

- Pinned `Microsoft.OpenApi` to `3.11.1` to avoid vulnerable `3.5.1` (`GHSA-v5pm-xwqc-g5wc`).
- Eliminated `net8.0` and `net9.0` build warnings from `Microsoft.SourceLink.GitHub` (`System.IO.Hashing`) and local restore failures caused by the Husky pre-restore target on `.NET 10`-only hosts.
- Fixed OpenAPI structural defects in synthetic property, `$value`, and `$ref` paths (missing `{key}` path parameters, duplicate `operationId` values across shared entity types, missing inherited properties, bare enum and complex schemas, and invalid `$ref` verbs).
- Fixed `ODataEndpointPathProvider` route prefix normalization, empty-prefix cross-route leakage, silent segment dropping, case-sensitive path and method merging, and stale endpoint caching.
- Fixed query option injection so `$format` and pagination notes apply consistently, `$top` bounds are clamped, and singletons, `$metadata`, `$count`, `$value`, `$ref`, and single-entity paths do not receive collection query parameters.
- Guarded against upstream `Microsoft.OpenApi.OData` `3.2.1` `ArgumentNullException` crashes on valid media-entity (`HasStream = true`) EDM models.
- Fixed server URL normalization (`host` and `basePath` handling and `//` prevention) and options deep-copy isolation in `ConfigureSwaggerODataGeneratorOptions`.

## [2.0.1] - 2026-02-08

### Changed

- Standardized MinVer configuration so package versions derive consistently from git tags.
- Clarified maintainer release workflow for tag-driven versioning in `DEVGUIDE.md`.
- Switched NuGet publishing workflow from long-lived API key auth to nuget.org Trusted Publisher (OIDC via `NuGet/login@v1`).

### Fixed

- Added release workflow validation that checks `.nupkg` version matches the release tag before pushing to NuGet.

## [2.0.0] - 2026-02-08

### Added

- Added initial documentation reference at `DOCUMENTATION.md`.
- Added maintainer and release process docs: `DEVGUIDE.md` and `MAINTAINERS.md`.
- Added contribution governance files in `.github/CONTRIBUTING.md` and `.github/PULL_REQUEST_TEMPLATE.md`.
- Added Swagger UI demo animation (`.webp`) to `README.md`. (#138)

### Changed

- Upgraded to modern OpenAPI and Swashbuckle packages and migrated API usage to the current OpenAPI model.
- Made enhanced OData Swagger registration the default path and marked legacy `AddSwaggerGenOData` as an obsolete compatibility shim.
- Moved the manual validation app into samples as `Examples/ValidationHarness`.
- Aligned OData package versions for dependency compatibility.
- Migrated the test stack to MSTest and Microsoft.Testing.Platform and enabled analyzers.
- Removed FluentAssertions from tests.
- Updated packaging and docs workflow so the package README ships inside the NuGet package.
- Upgraded GitHub Actions workflow action versions to current releases. (#139)

### Fixed

- Resolved PR #137 review issues and endpoint and query-options wiring mismatches.
- Fixed multiple path handling and route prefix trimming edge cases.
- Eliminated build warnings across solution and CI builds.

## [1.x and earlier]

Historical releases before this file are available through GitHub releases and tags.

# Release Notes

All notable changes to this project are documented in this file.

The format is inspired by Keep a Changelog and uses semantic versioning.

## [Unreleased]

### Added

- Added coverage collection (`Microsoft.Testing.Extensions.CodeCoverage`) with an 80 percent line-coverage gate in CI.
- Added `Examples/ValidationHarness` to the solution and CI build validation.
- Library now multi-targets `net8.0;net9.0;net10.0`.
- Added generator configuration options (`EnableDocumentCaching`, `GenerateAdditionalODataPaths`, `ConfigureOpenApiConvertSettings`) on `SwaggerODataGeneratorOptions`.
- Added thread-safe OpenAPI document caching with automatic `EndpointDataSource` change-token invalidation.
- Added support for executing registered Swashbuckle sync/async `IDocumentFilter` instances and hybrid fallback to Swashbuckle's `SwaggerGenerator` for non-OData Swagger documents.

### Changed

- Minimized direct library dependencies to four packages: `Microsoft.AspNetCore.OData` (`9.7.1`), `Microsoft.OpenApi.OData` (`3.2.1`), `Microsoft.OpenApi` (`3.11.1`), and `Swashbuckle.AspNetCore.SwaggerGen` (`10.3.0`). Removed redundant direct pins (`Microsoft.OData.Core`, `Microsoft.OData.Edm`, `Swashbuckle.AspNetCore.Swagger`) and `Microsoft.SourceLink.GitHub` (now handled by built-in .NET 8+ SDK Source Link).
- Scoped `MinVer` (`8.0.0`) to `Source/Directory.Build.props` so tests and examples do not pull versioning tooling.
- Pruned unused and redundant packages from tests (`Moq`, `Microsoft.OData.ModelBuilder`, `MSTest.Analyzers`, and dead analyzer/coverage `Update` entries) and aligned `Examples/SimpleOdataApi` and `Examples/ValidationHarness` on `Swashbuckle.AspNetCore.SwaggerUI` (`10.3.0`).
- Replaced Cake, Husky, and CSharpier local tool dependencies (`build.cake`, `dotnet-tools.json`, `.husky/`) with direct `dotnet build`, `dotnet test`, and `dotnet pack` commands in local builds and CI (`.github/workflows/build.yml`).
- Removed unused root `release-drafter.yml` and stale solution entries (`appveyor.yml`, `azure-pipelines.yml`, duplicate `.github` folder).
- Removed `TreatWarningsAsErrors=False` overrides so the root `TreatWarningsAsErrors=true` quality gate applies to Source, Tests, and samples.
- Fixed machine-specific absolute paths in `Examples/SimpleOdataApi` project file.
- Documented public strong-name key (`Key.snk`) rationale for OSS signing.

### Fixed

- Pinned `Microsoft.OpenApi` to `3.11.1` to avoid vulnerable `3.5.1` (`GHSA-v5pm-xwqc-g5wc`).
- Eliminated `net8.0`/`net9.0` build warnings from `Microsoft.SourceLink.GitHub` (`System.IO.Hashing`) and local restore failures caused by the Husky pre-restore target on `.NET 10`-only hosts.
- Fixed OpenAPI structural defects in synthetic property, `$value`, and `$ref` paths (missing `{key}` path parameters, duplicate `operationId`s across shared entity types, missing inherited properties, bare enum/complex schemas, and invalid `$ref` verbs).
- Fixed `ODataEndpointPathProvider` route prefix normalization, empty-prefix cross-route leakage, silent segment dropping, case-sensitive path/method merging, and stale endpoint caching.
- Fixed query option injection so `$format` and pagination notes apply consistently, `$top` bounds are clamped, and singletons, `$metadata`, `$count`, `$value`, `$ref`, and single-entity paths do not receive collection query parameters.
- Guarded against upstream `Microsoft.OpenApi.OData` `3.2.1` `ArgumentNullException` crashes on valid media-entity (`HasStream = true`) EDM models.
- Fixed server URL normalization (`host`/`basePath` handling and `//` prevention) and options deep-copy isolation in `ConfigureSwaggerODataGeneratorOptions`.

## [2.0.1] - 2026-02-08

### Added

### Changed

- Standardized MinVer configuration so package versions are derived consistently from git tags.
- Clarified maintainer release workflow for tag-driven versioning in `DEVGUIDE.md`.
- Switched NuGet publishing workflow from long-lived API key auth to nuget.org Trusted Publisher (OIDC via `NuGet/login@v1`).

### Fixed

- Added release workflow validation that checks `.nupkg` version matches the release tag before pushing to NuGet.

## [2.0.0] - 2026-02-08

### Added

- Added a canonical documentation reference at `DOCUMENTATION.md`.
- Added maintainer/release process docs: `DEVGUIDE.md` and `MAINTAINERS.md`.
- Added contribution governance updates in `.github/CONTRIBUTING.md` and `.github/PULL_REQUEST_TEMPLATE.md`.
- Added Swagger UI demo animation (`.webp`) to `README.md`. (#138)

### Changed

- Upgraded to modern OpenAPI + Swashbuckle stack and migrated API usage to the current OpenAPI model.
- Made enhanced OData Swagger registration the default path and marked legacy `AddSwaggerGenOData` as an obsolete compatibility shim.
- Moved the manual validation app into samples as `Examples/ValidationHarness`.
- Aligned OData package versions for dependency compatibility.
- Migrated the test stack to MSTest + Microsoft.Testing.Platform and enabled analyzers.
- Removed FluentAssertions from tests.
- Updated packaging/docs workflow: package README is included in NuGet package, and pack target focuses on the library project.
- Upgraded GitHub Actions workflow action versions to current releases. (#139)

### Fixed

- Resolved PR #137 review issues and endpoint/query-options wiring mismatches.
- Fixed multiple path handling and route prefix trimming edge cases.
- Eliminated build warnings across solution and CI builds.

## [1.x and earlier]

Historical releases before introducing this file are available through GitHub releases and tags.

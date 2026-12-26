# Maintainer guide

Guide for building, testing, documenting, and releasing `Swashbuckle.AspNetCore.Community.OData`.

## Principles

- Keep the package focused on OData and Swashbuckle OpenAPI integration.
- Keep docs, tests, and release notes aligned with code changes.
- Treat `AddSwaggerGenForOData` and `AddEnhancedSwaggerGenOData` as the primary registration APIs.
- Keep obsolete APIs only as compatibility shims during migration windows.
- Never ship with failing CI or unaddressed vulnerability warnings.

## Local validation

Run these commands before opening or merging a pull request:

```bash
dotnet build Swashbuckle.AspNetCore.Community.OData.sln -c Release
dotnet test --project Tests/Swashbuckle.AspNetCore.Community.OData.Test/Swashbuckle.AspNetCore.Community.OData.Test.csproj -c Release --no-build -- --coverage --coverage-output-format cobertura
dotnet pack Source/Swashbuckle.AspNetCore.Community.OData/Swashbuckle.AspNetCore.Community.OData.csproj -c Release --no-build --include-symbols -o ./Artefacts
```

Check the 80 percent line-coverage gate locally (requires `pwsh`):

```bash
./scripts/Check-Coverage.ps1 -Threshold 0.80
```

The library multi-targets `net8.0;net9.0;net10.0`. Tests and samples target `net10.0`.
Keep `TreatWarningsAsErrors=true` in the root `Directory.Build.props` active for all projects, and do not reintroduce per-project overrides without a tracked reason.

For manual Swagger UI checks, follow [Examples/ValidationHarness/VALIDATION_CHECKLIST.md](Examples/ValidationHarness/VALIDATION_CHECKLIST.md).

## Documentation structure

Update the matching file whenever behavior changes:

- `README.md` for installation, quick start, and version compatibility (packed into the NuGet package, so use absolute GitHub URLs for links and images)
- `docs/configuration.md` for options and extension method reference
- `docs/how-to.md` for task-focused recipes
- `docs/architecture.md` for pipeline internals and design tradeoffs
- `RELEASE_NOTES.md` for changelog entries and breaking changes

## Dependency policy

- Keep direct library dependencies minimal: `Microsoft.AspNetCore.OData`, `Microsoft.OpenApi.OData`, `Microsoft.OpenApi`, and `Swashbuckle.AspNetCore.SwaggerGen`.
- Let `Microsoft.OData.Core`, `Microsoft.OData.Edm`, and `Swashbuckle.AspNetCore.Swagger` flow transitively instead of maintaining redundant direct pins.
- Keep `Microsoft.OpenApi` pinned above vulnerable `3.5.1` (`GHSA-v5pm-xwqc-g5wc`).
- Keep `Swashbuckle.AspNetCore.SwaggerGen` conditional per target framework: `10.3.0` on `net8.0` and `net9.0`, and `11.0.1` on `net10.0`.
- Keep `MinVer` scoped to `Source/Directory.Build.props` and rely on built-in .NET 8+ SDK Source Link instead of `Microsoft.SourceLink.GitHub`.
- Review release notes before major upgrades, especially when OpenAPI object model types change.

Check for outdated packages:

```bash
dotnet list Swashbuckle.AspNetCore.Community.OData.sln package --outdated
```

## Release process

1. Confirm `main` is green and up to date.
2. Update `RELEASE_NOTES.md`: move items from `Unreleased` into a versioned heading and list breaking changes explicitly.
3. Commit the release notes and documentation updates.
4. Create and push a semantic version tag with a `v` prefix (for example `v2.1.0`). MinVer derives the package version from the git tag.
5. Publish a GitHub release from the tag.
6. Confirm the NuGet package version and release notes match the tag.

### NuGet trusted publishing prerequisites

- Configure a nuget.org Trusted Publisher policy for this repository:
  - Repository owner: `Tiberriver256`
  - Repository: `Swashbuckle.AspNetCore.Community.OData`
  - Workflow file: `build.yml`
  - Environment: `NuGet`
- Set the `NUGET_USER` secret in the repository or `NuGet` environment to the nuget.org profile name.

## CI workflow

- `.github/workflows/build.yml` runs on push, pull request, release, and manual dispatch.
- The build matrix tests Ubuntu, Windows, and macOS.
- Packaging and NuGet publishing run on release tags.

## Pull request checklist for maintainers

Before merging a pull request, verify:

- Tests cover new or changed behavior.
- Documentation matches the code.
- `RELEASE_NOTES.md` reflects user-visible changes.
- All required CI jobs pass.

# Contributing

Thank you for contributing to `Swashbuckle.AspNetCore.Community.OData`.

## Before opening a pull request

1. Check [open issues](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/issues).
2. For non-trivial changes, open an issue to discuss the design first.
3. Confirm your proposal fits the package scope: OData and Swashbuckle OpenAPI generation.

## Development workflow

### Build and test locally

```bash
dotnet build Swashbuckle.AspNetCore.Community.OData.sln -c Release
dotnet test --project Tests/Swashbuckle.AspNetCore.Community.OData.Test/Swashbuckle.AspNetCore.Community.OData.Test.csproj -c Release --no-build
dotnet pack Source/Swashbuckle.AspNetCore.Community.OData/Swashbuckle.AspNetCore.Community.OData.csproj -c Release --no-build --include-symbols
```

### Code quality expectations

- Fix style and analyzer warnings in touched code (`TreatWarningsAsErrors=true` is enabled solution-wide).
- Add or update tests for behavior changes.
- Keep API behavior and documentation aligned.

## Documentation requirements

For behavior-changing pull requests, update the matching files:

- `README.md` for installation, quick start, and version compatibility
- `docs/configuration.md` for options and extension method reference
- `docs/how-to.md` for usage recipes
- `docs/architecture.md` for pipeline or design changes
- `RELEASE_NOTES.md` for notable changes and breaking changes

## Pull request checklist

- [ ] Linked related issues
- [ ] Added or updated tests
- [ ] Updated docs where applicable
- [ ] Updated `RELEASE_NOTES.md` where applicable
- [ ] Verified local build and tests pass

## Branch and merge notes

- Keep pull requests focused on one logical change.
- Include migration notes when introducing breaking changes.
- Do not merge with failing required checks.

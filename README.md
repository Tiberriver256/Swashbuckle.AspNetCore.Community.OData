# Swashbuckle.AspNetCore.Community.OData

[![Build](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/actions/workflows/build.yml)
[![NuGet](https://img.shields.io/nuget/v/Swashbuckle.AspNetCore.Community.OData)](https://www.nuget.org/packages/Swashbuckle.AspNetCore.Community.OData)
[![NuGet downloads](https://img.shields.io/nuget/dt/Swashbuckle.AspNetCore.Community.OData)](https://www.nuget.org/packages/Swashbuckle.AspNetCore.Community.OData)

Endpoint-aware OpenAPI generation for ASP.NET Core OData APIs on Swashbuckle. It combines ASP.NET Core endpoint routing with `Microsoft.OpenApi.OData` EDM conversion so generated specs match your real controllers, query constraints, authorization attributes, and XML comments.

## Quick start

### Install the package

Install the library and a UI package such as `Swashbuckle.AspNetCore.SwaggerUI`:

```bash
dotnet add package Swashbuckle.AspNetCore.Community.OData
dotnet add package Swashbuckle.AspNetCore.SwaggerUI
```

### Register OData Swagger generation

Register OData and call `AddSwaggerGenForOData()` in `Program.cs`. When you do not specify documents explicitly, the generator discovers routes from `ODataOptions.RouteComponents`, reads `[EnableQuery]` constraints from your controllers, and derives query hints from your EDM model.

```csharp
using Microsoft.AspNetCore.OData;
using Microsoft.OData.ModelBuilder;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);
var modelBuilder = new ODataConventionModelBuilder();
modelBuilder.EntitySet<Product>("Products");

builder.Services.AddControllers()
    .AddOData(o => o.AddRouteComponents("odata", modelBuilder.GetEdmModel()).EnableQueryFeatures(100));
builder.Services.AddSwaggerGenForOData();

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.Run();
```

Open `/swagger` and run **Try it out** on `GET /Products`. Optional query parameters omit `schema.Default`, so empty inputs do not send placeholder filters and the request returns `200`.

### Use Scalar instead of Swagger UI

Install `Scalar.AspNetCore` instead of `Swashbuckle.AspNetCore.SwaggerUI`, add `using Scalar.AspNetCore;`, and replace `app.UseSwaggerUI()` with:

```csharp
app.UseSwagger();
app.MapScalarApiReference(o => o.OpenApiRoutePattern = "/swagger/{documentName}/swagger.json");
```

Open `/scalar/v1` to view the generated reference.

## Compatibility matrix

| Target framework | `Swashbuckle.AspNetCore.SwaggerGen` | `Microsoft.AspNetCore.OData` | `Microsoft.OpenApi.OData` | `Microsoft.OpenApi` |
| --- | --- | --- | --- | --- |
| `net10.0` | `11.0.1` | `9.7.1` | `3.2.1` | `3.11.1` |
| `net9.0` | `10.3.0` | `9.7.1` | `3.2.1` | `3.11.1` |
| `net8.0` | `10.3.0` | `9.7.1` | `3.2.1` | `3.11.1` |

Match `Swashbuckle.AspNetCore.SwaggerUI` to the `Swashbuckle.AspNetCore.SwaggerGen` major version for your target framework (`11.x` on `net10.0`, `10.x` on `net8.0` and `net9.0`), or use `Scalar.AspNetCore`. `Microsoft.OData.Core`, `Microsoft.OData.Edm`, and `Swashbuckle.AspNetCore.Swagger` resolve transitively.

## What it generates

- **Endpoint-accurate OData paths.** Reads ASP.NET Core `EndpointDataSource` templates so documented paths and HTTP methods match mapped controllers.
- **Zero-config route discovery.** Automatically creates `"v1"` for a single OData route, or one document per route prefix when multiple routes exist.
- **Per-endpoint `[EnableQuery]` reflection and EDM examples.** Intersects global query settings with each action's `[EnableQuery]` limits and derives `$filter`, `$select`, `$expand`, and `$orderby` hints from the entity type.
- **Controller metadata bridge.** Maps `SecuritySchemes`, `[Authorize]`, `[AllowAnonymous]`, XML doc comments (`<summary>` and `<remarks>`), `[Obsolete]`, `[Tags]`, and `[ProducesResponseType]` onto OData operations.
- **Hybrid REST support and shared parameters.** Opt in to `MergeNonODataEndpoints` to combine OData and standard REST endpoints in one document, and `UseComponentQueryParameters` to deduplicate shared query parameters under `components.parameters`.
- **Thread-safe document caching and mismatch diagnostics.** Caches generated documents until `EndpointDataSource` change tokens fire, and logs structured warnings through `ILogger` when a configured route matches zero endpoints.

## Swagger UI preview

![Swagger UI preview](https://raw.githubusercontent.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/main/Images/swagger-ui-demo.webp)

## Documentation

- [Configuration reference](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/docs/configuration.md) lists all DI extensions, options properties, controller metadata mappings, and `ILogger` diagnostics.
- [How-to guides](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/docs/how-to.md) cover JWT auth, XML comments, hybrid OData and REST merging, multi-route versioning, troubleshooting, and migration.
- [Architecture and design decisions](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/docs/architecture.md) explain the design rationale and trade-offs.
- [Release notes](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/RELEASE_NOTES.md) track version history and breaking changes.
- [Maintainer guide](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/DEVGUIDE.md) documents local validation, coverage checks, and release publishing.

## Examples

- [SimpleOdataApi](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/tree/main/Examples/SimpleOdataApi) shows a minimal ASP.NET Core OData API with Swagger UI.
- [ValidationHarness](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/tree/main/Examples/ValidationHarness) exercises CRUD operations, functions, actions, singletons, complex types, and multi-version OData routes.

## Contributing and license

Read the [contributing guidelines](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/.github/CONTRIBUTING.md) before opening a pull request. This project uses the [MIT License](https://github.com/tiberriver256/Swashbuckle.AspNetCore.Community.OData/blob/main/LICENSE.md).

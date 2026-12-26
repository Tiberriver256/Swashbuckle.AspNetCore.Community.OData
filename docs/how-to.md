# How-to guides

Each guide solves one task. For full option tables and defaults, see [Configuration reference](./configuration.md).

## Add JWT bearer authentication and document `[Authorize]` endpoints

Define a security scheme inside `ConfigureSwaggerGen`. The generator copies configured schemes onto the OData document, attaches security requirements to actions with `[Authorize]`, adds `401` and `403` responses, and respects `[AllowAnonymous]`.

```csharp
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;

builder.Services.AddSwaggerGenForOData(options =>
{
    options.ConfigureSwaggerGen = swagger =>
    {
        swagger.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Enter a JWT bearer token."
        });
    };
});
```

## Include XML documentation comments and controller metadata

Enable XML documentation output in your `.csproj`:

```xml
<PropertyGroup>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
```

If `<AssemblyName>.xml` sits next to your controller assembly, the generator discovers it automatically. To register additional XML files (for example from a shared contracts assembly), call `IncludeXmlComments`:

```csharp
using System.Reflection;

builder.Services.AddSwaggerGenForOData(options =>
{
    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    options.IncludeXmlComments(xmlPath);
});
```

Controller attributes require no extra configuration:

- XML `<summary>` and `<remarks>` on controller actions populate `operation.Summary` and `operation.Description`.
- `[Obsolete]` sets `deprecated: true`.
- `[Tags("Catalog")]` sets operation tags.
- `[ProducesResponseType(StatusCodes.Status404NotFound)]` adds declared status codes to `operation.Responses`.

## Merge OData and REST endpoints into one document

Set `MergeNonODataEndpoints = true` to include standard `[ApiController]` and minimal API endpoints alongside OData paths in one OpenAPI document. Set `UseComponentQueryParameters = true` to deduplicate shared query parameters into `components.parameters` for smaller specs and cleaner generated SDKs.

```csharp
builder.Services.AddSwaggerGenForOData(options =>
{
    options.MergeNonODataEndpoints = true;
    options.UseComponentQueryParameters = true;
});
```

To expose OData and REST endpoints as separate documents instead, leave `MergeNonODataEndpoints = false` and register the REST document inside `ConfigureSwaggerGen`:

```csharp
builder.Services.AddSwaggerGenForOData(options =>
{
    options.AddDocument("odata", "odata", new OpenApiInfo { Title = "OData API", Version = "v1" });
    options.ConfigureSwaggerGen = swagger =>
    {
        swagger.SwaggerDoc("rest", new OpenApiInfo { Title = "REST API", Version = "v1" });
    };
});
```

Do not call a second top-level `builder.Services.AddSwaggerGen(...)` after `AddSwaggerGenForOData(...)`.

## Configure multiple OData routes and versions

Match the second argument of `AddDocument(name, odataRoute, info)` to each prefix registered in `AddRouteComponents(prefix, model)`:

```csharp
builder.Services.AddControllers()
    .AddOData(o => o
        .AddRouteComponents("api/v1", GetV1Model())
        .AddRouteComponents("api/v2", GetV2Model())
        .EnableQueryFeatures(100));

builder.Services.AddSwaggerGenForOData(options =>
{
    options.AddDocument("v1", "api/v1", new OpenApiInfo { Title = "Catalog API", Version = "v1" });
    options.AddDocument("v2", "api/v2", new OpenApiInfo { Title = "Catalog API", Version = "v2" });
});
```

Expose both documents in Swagger UI:

```csharp
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Catalog API v1");
    c.SwaggerEndpoint("/swagger/v2/swagger.json", "Catalog API v2");
});
```

## Customize query options per endpoint with `[EnableQuery]`

Decorate individual controller actions with `[EnableQuery]` to restrict allowed query parameters and page limits in both runtime execution and OpenAPI documentation:

```csharp
[HttpGet]
[EnableQuery(
    AllowedQueryOptions = AllowedQueryOptions.Filter | AllowedQueryOptions.Select | AllowedQueryOptions.Top,
    MaxTop = 50,
    PageSize = 25)]
public IQueryable<Product> Get() => this.db.Products;
```

For `GET /Products`, the generator emits only `$filter`, `$select`, and `$top`, sets `$top` `maximum` to `50`, notes the `25` page size, and derives `$filter` and `$select` hints from `Product`'s EDM properties.

## Customize `OpenApiConvertSettings` or opt in to synthetic OData paths

Use `ConfigureOpenApiConvertSettings` to tune `Microsoft.OpenApi.OData` options (for example disabling schema examples on large models), and set `GenerateAdditionalODataPaths = true` only when you want synthetic property, media `$value`, and navigation `$ref` paths beyond mapped controllers:

```csharp
builder.Services.AddSwaggerGenForOData(options =>
{
    options.GenerateAdditionalODataPaths = true;
    options.ConfigureOpenApiConvertSettings = settings =>
    {
        settings.ShowSchemaExamples = false;
        settings.EnableKeyAsSegment = true;
    };
});
```

## Troubleshoot missing routes, paths, or query options

### Inspect `ILogger` mismatch diagnostics

Enable `Warning` logging for `Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator.EnhancedSwaggerODataGenerator`. If an OData document resolves zero paths, the warning prints the configured prefix alongside every OData prefix discovered in `EndpointDataSource`.

### Fix missing OData documents or paths

1. Confirm `app.MapControllers()` runs in the request pipeline.
2. Confirm the route prefix in `AddDocument(name, odataRoute, info)` matches `AddRouteComponents(prefix, model)`.
3. Confirm conventional controllers inherit `ODataController` and match entity set names, or that attribute routes include the OData route prefix.
4. Confirm `GenerateAdditionalODataPaths = true` if you expect synthetic property or `$ref` paths that have no controller action.

### Fix missing or unexpected query options

1. Check the action's `[EnableQuery(AllowedQueryOptions = ...)]` attribute, because disabled query options are intentionally omitted.
2. Check `ODataQueryOptionsSettings` (for example `EnableSearch` defaults to `false`).
3. Confirm the endpoint is a collection endpoint. Singletons, keyed single-entity paths, `/$count`, `/$value`, `/$ref`, and `/$metadata` do not receive collection query parameters.

## Migrate from earlier APIs

### Migrate from `AddSwaggerGenOData`

Replace obsolete `AddSwaggerGenOData` with `AddSwaggerGenForOData`:

```csharp
// Before
services.AddSwaggerGenOData(opt =>
{
    opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "My API", Version = "v1" });
});

// After
services.AddSwaggerGenForOData(opt =>
{
    opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "My API", Version = "v1" });
});
```

### Migrate from `AddEnhancedSwaggerGenODataWithQueryOptions`

Move `odataSetupAction`, `queryOptionsSettings`, and any separate `AddSwaggerGen` call into one `AddSwaggerGenForOData` callback so documents, query settings, security schemes, and filters stay in one place.

### Migrate from `Microsoft.OpenApi` 1.x or Swashbuckle 6.x to 9.x

- Replace `Microsoft.OpenApi.Models` imports with `Microsoft.OpenApi`.
- Replace `OperationType` keys with `System.Net.Http.HttpMethod`.
- Align `Swashbuckle.AspNetCore.SwaggerUI` with your target framework (`11.x` on `net10.0`, `10.x` on `net8.0` and `net9.0`).

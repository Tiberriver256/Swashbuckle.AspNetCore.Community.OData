# Configuration reference

This page lists every public registration method, configuration option, metadata mapping, and diagnostic emitted by `Swashbuckle.AspNetCore.Community.OData`.

## Dependency injection extensions

Namespace: `Swashbuckle.AspNetCore.Community.OData.DependencyInjection`.

| Method | Purpose | Status |
| --- | --- | --- |
| `AddSwaggerGenForOData(Action<ODataSwaggerGenOptions>? = null)` | Primary entry point. Registers `EnhancedSwaggerODataGenerator`, singleton `ODataSwaggerDocumentCache`, query-options settings, and optional `SwaggerGenOptions` configuration. | Recommended |
| `AddEnhancedSwaggerGenOData(Action<SwaggerGenODataOptions>? = null)` | Registers `EnhancedSwaggerODataGenerator` and options without calling `AddSwaggerGen`. | Advanced |
| `AddEnhancedSwaggerGenODataWithQueryOptions(Action<SwaggerGenODataOptions>? = null, ODataQueryOptionsSettings? = null)` | Calls `AddEnhancedSwaggerGenOData`, wires `ODataQueryOptionsSettings`, and adds `ODataQueryOptionsDocumentFilter` through `AddSwaggerGen`. | Supported |
| `AddODataSwaggerGen(Action<SwaggerGenOptions>? = null)` | Registers `ODataQueryOptionsDocumentFilter` with standard Swashbuckle `SwaggerGenerator` without replacing `ISwaggerProvider`. | Specialized |
| `AddSwaggerGenOData(Action<SwaggerGenODataOptions>)` | Forwards to `AddEnhancedSwaggerGenOData`. | `[Obsolete]` (removed in v3) |
| `ConfigureSwaggerODataGen(Action<SwaggerGenODataOptions>)` | Forwards to `services.Configure(setupAction)`. | `[Obsolete]` (removed in v3) |

Do not call a second top-level `services.AddSwaggerGen(...)` after `AddSwaggerGenForOData` or `AddEnhancedSwaggerGenODataWithQueryOptions`. Configure Swashbuckle security schemes, filters, and non-OData documents through `ODataSwaggerGenOptions.ConfigureSwaggerGen`.

## `ODataSwaggerGenOptions`

Passed to `AddSwaggerGenForOData`.

| Member | Type | Default | Behavior |
| --- | --- | --- | --- |
| `AddDocument(name, odataRoute, info)` | Method | Auto-discovered | Maps a Swagger document name to an OData route prefix and `OpenApiInfo`. |
| `IncludeXmlComments(filePath)` | Method | Empty list | Registers an XML documentation file path for controller action summary and remarks enrichment. Throws if `filePath` is blank. |
| `QueryOptionsSettings` | `ODataQueryOptionsSettings` | New instance | Controls query parameter generation, limits, and example overrides. |
| `EnableDocumentCaching` | `bool` | `true` | Caches generated documents until `EndpointDataSource`, EDM model, or options change. |
| `GenerateAdditionalODataPaths` | `bool` | `false` | Appends synthetic property, media `$value`, and navigation `$ref` paths beyond discovered controller endpoints. |
| `MergeNonODataEndpoints` | `bool` | `false` | Merges non-OData MVC and minimal API endpoints into the same OpenAPI document as the OData route. |
| `UseComponentQueryParameters` | `bool` | `false` | Emits reusable query parameters in `components.parameters` and references them via `$ref` on operations without per-endpoint overrides. |
| `ConfigureOpenApiConvertSettings` | `Action<OpenApiConvertSettings>?` | `null` | Customizes `Microsoft.OpenApi.OData` conversion settings before EDM conversion. |
| `ConfigureSwaggerGen` | `Action<SwaggerGenOptions>?` | `null` | Configures Swashbuckle security definitions, document filters, and separate non-OData Swagger documents. |

## `SwaggerODataGeneratorOptions`

Accessed through `SwaggerGenODataOptions.SwaggerGeneratorODataOptions`. `SwaggerGenODataOptionsExtensions` provides fluent `SwaggerDoc(name, odataRoute, info)` and `IncludeXmlComments(filePath)` helpers.

| Property | Type | Default | Behavior |
| --- | --- | --- | --- |
| `SwaggerDocs` | `IDictionary<string, (string OdataRoute, OpenApiInfo ApiInfo)>` | Auto-discovered if empty | Maps Swagger document names to OData route prefixes and `OpenApiInfo`. |
| `EdmModels` | `IDictionary<string, IEdmModel>` | Merged from `ODataOptions.RouteComponents` | Maps OData route prefixes to EDM models. Manual entries take precedence over route components with the same key. |
| `QueryOptionsSettings` | `ODataQueryOptionsSettings` | New instance | Controls query parameter generation. |
| `EnableDocumentCaching` | `bool` | `true` | Caches generated documents per `(documentName, host, basePath, routePrefix)` with automatic `IChangeToken` invalidation. |
| `GenerateAdditionalODataPaths` | `bool` | `false` | Appends OpenAPI-valid synthetic property, media `$value`, and navigation `$ref` paths for entity sets and singletons. |
| `MergeNonODataEndpoints` | `bool` | `false` | Merges non-OData endpoints discovered by `IApiDescriptionGroupCollectionProvider` into the OData document. |
| `UseComponentQueryParameters` | `bool` | `false` | Stores shared query parameters under `components.parameters` using keys `odata-filter`, `odata-select`, `odata-expand`, `odata-orderby`, `odata-top`, `odata-skip`, `odata-count`, `odata-search`, and `odata-format`. |
| `XmlDocumentationPaths` | `IList<string>` | Empty list | XML documentation file paths loaded for controller action descriptions. |
| `ConfigureOpenApiConvertSettings` | `Action<OpenApiConvertSettings>?` | `null` | Callback invoked on `OpenApiConvertSettings` before `model.ConvertToOpenApi(settings)`. |

### Auto-discovery of `ODataOptions.RouteComponents`

When `SwaggerDocs` is empty and `EdmModels` contains routes populated from `ODataOptions.RouteComponents`:

- If one route exists, the generator registers document `"v1"` mapped to that route, using `IWebHostEnvironment.ApplicationName` (or `"OData API"` if unavailable) as `OpenApiInfo.Title`.
- If multiple routes exist, the generator registers one document per route using the normalized route prefix as the document name (using `"v1"` for the empty root prefix `""`).

## `ODataQueryOptionsSettings`

Namespace: `Swashbuckle.AspNetCore.Community.OData.OpenApi`.

| Property | Type | Default | Behavior |
| --- | --- | --- | --- |
| `EnableFilter` | `bool` | `true` | Emits `$filter` when allowed by the endpoint. |
| `EnableSelect` | `bool` | `true` | Emits `$select` when allowed by the endpoint. |
| `EnableExpand` | `bool` | `true` | Emits `$expand` when allowed by the endpoint. |
| `EnableOrderBy` | `bool` | `true` | Emits `$orderby` when allowed by the endpoint. |
| `EnableTop` | `bool` | `true` | Emits `$top` when allowed by the endpoint. |
| `EnableSkip` | `bool` | `true` | Emits `$skip` when allowed by the endpoint. |
| `EnableCount` | `bool` | `true` | Emits `$count` when allowed by the endpoint. |
| `EnableSearch` | `bool` | `false` | Emits `$search` when allowed by the endpoint. |
| `EnableFormat` | `bool` | `true` | Emits `$format` with OData JSON metadata enum values. |
| `EnablePagination` | `bool` | `true` | Appends `@odata.count` and `@odata.nextLink` notes to collection `200` responses without mutating shared `components.schemas` or `components.responses`. |
| `MaxTop` | `int` | `100` | Sets `$top` `schema.Maximum` when greater than `0`. Clamped to `>= 0`. |
| `DefaultTop` | `int` | `50` | Stored on settings and clamped to `[0, MaxTop]`. Not emitted as `schema.Default` so interactive UIs do not auto-submit `$top`. |
| `DeriveExamplesFromEdm` | `bool` | `true` | Derives entity-specific `$filter`, `$select`, `$expand`, and `$orderby` hints in parameter descriptions from the target `IEdmEntityType`. |
| `FilterExample` | `string?` | `null` | Explicit `parameter.Example` override for `$filter`. |
| `SelectExample` | `string?` | `null` | Explicit `parameter.Example` override for `$select`. |
| `ExpandExample` | `string?` | `null` | Explicit `parameter.Example` override for `$expand`. |
| `OrderByExample` | `string?` | `null` | Explicit `parameter.Example` override for `$orderby`. |

### Per-endpoint `[EnableQuery]` reflection

When a matched `RouteEndpoint` carries `EnableQueryAttribute` metadata:

- Each query flag in `ODataQueryOptionsSettings` is intersected with `EnableQueryAttribute.AllowedQueryOptions`.
- If `EnableQueryAttribute.MaxTop > 0`, the effective `$top` maximum is the lower positive value of `EnableQueryAttribute.MaxTop`, `ODataOptions.QueryConfigurations.MaxTop`, and `ODataQueryOptionsSettings.MaxTop`.
- If `EnableQueryAttribute.PageSize > 0`, the `$top` description notes the server-driven page size.

Collection query parameters apply to entity set collections, collection navigation properties, and composable collection-returning functions. They are never added to singletons, `/`, `/$metadata`, `/$count`, `/$value`, `/$ref`, keyed single-entity paths, or key-as-segment paths.

## Controller metadata bridge

`EnhancedSwaggerODataGenerator` inspects each matched `RouteEndpoint` and maps ASP.NET Core metadata onto the corresponding `OpenApiOperation`.

| ASP.NET Core source | OpenAPI output |
| --- | --- |
| `SwaggerGeneratorOptions.SecuritySchemes` and `SecurityRequirements` | Copied to `document.Components.SecuritySchemes` and `document.Security`. |
| `[Authorize]` (`IAuthorizeData`) without `[AllowAnonymous]` | Attaches `OpenApiSecuritySchemeReference` entries on `operation.Security` and adds `401` and `403` responses if absent. |
| `[AllowAnonymous]` (`IAllowAnonymous`) | Omits operation-level security requirements even when the controller has `[Authorize]`. |
| XML `<summary>` and `<remarks>` (explicit paths or `<AssemblyName>.xml` next to controller assembly) | Populates `operation.Summary` and `operation.Description`. |
| `[Obsolete]` on controller class or action method | Sets `operation.Deprecated = true`. |
| `[Tags("...")]` (`ITagsMetadata`) | Adds tags to `document.Tags` and assigns them to `operation.Tags`. |
| `[ProducesResponseType]` (`IApiResponseMetadataProvider`) | Adds missing status code entries to `operation.Responses`. |

## Generated OpenAPI structure

- **Paths and HTTP methods.** `ODataEndpointPathProvider` normalizes route prefixes (including root `""` without cross-prefix leakage), merges paths and HTTP methods case-insensitively, translates `$ref` links with `ODataRefSegment`, and skips unsupported template segments rather than emitting truncated duplicate paths.
- **Server URLs.** Honors `host` and `basePath` passed to `GetSwagger(documentName, host, basePath)` and normalizes leading and trailing slashes so `//` protocol-relative URLs never occur.
- **Media entities.** `SafeODataPathProvider` filters four media-entity `$value` shapes that trigger `ArgumentNullException` in `Microsoft.OpenApi.OData 3.2.1` while keeping valid entity-set and stream-property paths intact.
- **Document filters.** Executes all registered sync `IDocumentFilter` and async `IDocumentAsyncFilter` instances from `SwaggerGeneratorOptions` (including in minimal DI containers without `IWebHostEnvironment`).

## Structured diagnostics (`ILogger`)

Logger category: `Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator.EnhancedSwaggerODataGenerator`.

| Level | Condition | Message details |
| --- | --- | --- |
| `Warning` | `EndpointDataSource` is present and `ODataEndpointPathProvider` returns zero paths for the document's route prefix. | Logs `documentName`, the configured route prefix, and either the list of OData prefixes actually found in `EndpointDataSource` or a prompt to verify `app.MapControllers()` and `AddRouteComponents(...)`. |

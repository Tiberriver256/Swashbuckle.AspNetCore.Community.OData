# Architecture and design decisions

This document explains why `Swashbuckle.AspNetCore.Community.OData` is structured the way it is and the trade-offs behind its defaults.

## Endpoint routing discovery with EDM conversion

`Microsoft.OpenApi.OData` converts an `IEdmModel` into an `OpenApiDocument` following the [OASIS OData OpenAPI mapping](https://github.com/oasis-tcs/odata-openapi). Running EDM conversion alone documents every theoretical OData path in the model, including HTTP verbs and routes that your controllers never implemented.

`ODataEndpointPathProvider` feeds real ASP.NET Core `RouteEndpoint` templates from `EndpointDataSource` into `Microsoft.OpenApi.OData`. That keeps generated OpenAPI paths and HTTP methods aligned with your actual controllers while preserving EDM schemas, keys, functions, actions, and navigation relationships.

Synthetic property, media `$value`, and navigation `$ref` paths (`GenerateAdditionalODataPaths`) are opt-in and default to `false`. On a 100-entity EDM model, unconditional synthetic path generation expands 205 routed paths to over 4,700 paths, more than doubling JSON payload size and end-to-end serialization cost.

## Zero-400 Swagger UI Try it out behavior

Interactive OpenAPI UIs such as Swagger UI pre-fill query inputs whenever an OpenAPI parameter declares `schema.Default` or an inline `example`. Earlier versions emitted `Default = 50` on `$top`, `Default = 0` on `$skip`, and hardcoded placeholder expressions on `$filter`. Clicking **Execute** in Swagger UI submitted those invalid expressions and returned `400 Bad Request`.

The generator now omits `schema.Default` on optional query parameters, places entity-specific examples derived from `IEdmEntityType` properties inside parameter descriptions, and emits `parameter.Example` only when you set an explicit override. Clicking **Execute** with untouched inputs now sends a clean request and returns `200 OK`.

## Document caching and invalidation

EDM-to-OpenAPI conversion and endpoint enrichment are CPU and allocation intensive on large models. `EnhancedSwaggerODataGenerator` caches generated `OpenApiDocument` instances in a singleton `ODataSwaggerDocumentCache` keyed by document name, host, base path, and normalized route prefix.

Cache entries capture the `EndpointDataSource` `IChangeToken` before building the document, alongside the `IEdmModel` reference and an options fingerprint covering query settings, `OpenApiInfo`, XML doc paths, and registered document filters. Any endpoint change, model swap, or configuration update invalidates the cached document automatically without stale reads.

## Unified hybrid OData and REST document merging

Many ASP.NET Core services expose OData entity sets alongside standard controllers or minimal APIs (such as authentication or health endpoints). When `MergeNonODataEndpoints` is `true`, `NonODataDocumentMerger` wraps `IApiDescriptionGroupCollectionProvider` to exclude endpoints carrying `IODataRoutingMetadata`, generates the REST OpenAPI document through Swashbuckle's `SwaggerGenerator`, and merges its paths, component schemas, security schemes, and tags into the OData document.

This avoids duplicate OData paths from MVC ApiExplorer while producing a single OpenAPI document suitable for Swagger UI, Scalar, Kiota, NSwag, and TypeScript client generators.

## Multi-target Swashbuckle 10.x and 11.x support

`Swashbuckle.AspNetCore.SwaggerGen` `11.x` drops support for `net8.0` and `net9.0` while adding OpenAPI 3.2 support on `net10.0`. Rather than dropping `net8.0` and `net9.0` users or pinning `.NET 10` consumers back to Swashbuckle 10, the package conditionally references `Swashbuckle.AspNetCore.SwaggerGen` `10.3.0` on `net8.0` and `net9.0` and `11.0.1` on `net10.0`. All three target frameworks pin `Microsoft.OpenApi` `3.11.1` to avoid the known vulnerability (`GHSA-v5pm-xwqc-g5wc`) in `Microsoft.OpenApi.OData` `3.2.1`'s transitive `3.5.1` floor.

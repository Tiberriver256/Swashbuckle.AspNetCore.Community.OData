// -----------------------------------------------------------------------------
// <copyright file="EnhancedSwaggerODataGenerator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Microsoft.OpenApi.OData;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator
{
    /// <summary>
    /// Enhanced Swagger generator for OData that uses actual endpoint routing data
    /// to produce accurate OpenAPI documentation with full OData query support.
    /// </summary>
    public class EnhancedSwaggerODataGenerator : ISwaggerProvider, IAsyncSwaggerProvider
    {
        private static readonly Action<ILogger, string, string, string, Exception?> LogNoMatchingEndpointsWithDiscoveredPrefixes =
            LoggerMessage.Define<string, string, string>(
                LogLevel.Warning,
                new EventId(1001, nameof(LogNoMatchingEndpointsWithDiscoveredPrefixes)),
                "No OData endpoints were found for Swagger document '{DocumentName}' with route prefix '{RoutePrefix}'. Discovered OData route prefixes in EndpointDataSource: {DiscoveredPrefixes}. Ensure the SwaggerDoc route prefix matches AddRouteComponents(...).");

        private static readonly Action<ILogger, string, string, Exception?> LogNoODataEndpointsFound =
            LoggerMessage.Define<string, string>(
                LogLevel.Warning,
                new EventId(1002, nameof(LogNoODataEndpointsFound)),
                "No OData endpoints were found for Swagger document '{DocumentName}' with route prefix '{RoutePrefix}'. Ensure app.MapControllers() is called and OData routes are registered via AddRouteComponents(...).");

        private readonly SwaggerODataGeneratorOptions generatorOptions;
        private readonly ODataQueryOptionsSettings queryOptionsSettings;
        private readonly IServiceProvider serviceProvider;
        private readonly ODataSwaggerDocumentCache documentCache;
        private readonly ILogger<EnhancedSwaggerODataGenerator>? logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="EnhancedSwaggerODataGenerator"/> class.
        /// </summary>
        /// <param name="options">The generator options.</param>
        /// <param name="serviceProvider">The service provider for accessing endpoint data.</param>
        public EnhancedSwaggerODataGenerator(
            IOptions<SwaggerODataGeneratorOptions> options,
            IServiceProvider serviceProvider)
        {
            this.generatorOptions = options?.Value ?? new SwaggerODataGeneratorOptions();
            this.queryOptionsSettings = this.generatorOptions.QueryOptionsSettings ?? new ODataQueryOptionsSettings();
            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            this.documentCache = this.serviceProvider.GetService<ODataSwaggerDocumentCache>() ?? new ODataSwaggerDocumentCache();
            this.logger = this.serviceProvider.GetService<ILogger<EnhancedSwaggerODataGenerator>>();
        }

        /// <inheritdoc/>
        public OpenApiDocument GetSwagger(string documentName, string? host = null, string? basePath = null)
        {
            if (!this.generatorOptions.SwaggerDocs.TryGetValue(documentName, out var docInfo))
            {
                if (this.TryCreateFallbackSwaggerGenerator(documentName, out var fallbackGenerator))
                {
                    return fallbackGenerator.GetSwagger(documentName, host, basePath);
                }

                throw new UnknownSwaggerDocument(documentName, this.GetKnownDocumentNames());
            }

            var (odataRoute, apiInfo) = docInfo;
            if (!this.TryResolveEdmModel(odataRoute, out var edmModel))
            {
                throw new UnknownODataEdm(odataRoute, this.generatorOptions.EdmModels.Select(d => d.Key));
            }

            var endpointDataSource = this.serviceProvider.GetService<EndpointDataSource>();
            var swaggerGenOptions = this.TryResolveSwaggerGeneratorOptions();
            var normalizedRoute = ODataEndpointPathProvider.NormalizePrefix(odataRoute);
            var globalMaxTop = this.ResolveGlobalMaxTop();

            if (!this.generatorOptions.EnableDocumentCaching)
            {
                return this.BuildOpenApiDocument(documentName, edmModel, normalizedRoute, apiInfo, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath);
            }

            var cacheKey = ODataSwaggerDocumentCache.CreateKey(documentName, host, basePath, normalizedRoute);
            var fingerprint = ODataSwaggerDocumentCache.ComputeOptionsFingerprint(
                this.generatorOptions,
                this.queryOptionsSettings,
                apiInfo,
                swaggerGenOptions,
                includeAsyncFilters: false,
                globalMaxTop);

            return this.documentCache.GetOrCreate(
                cacheKey,
                edmModel,
                endpointDataSource,
                fingerprint,
                () => this.BuildOpenApiDocument(documentName, edmModel, normalizedRoute, apiInfo, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath));
        }

        /// <inheritdoc/>
        public async Task<OpenApiDocument> GetSwaggerAsync(string documentName, string? host = null, string? basePath = null)
        {
            if (!this.generatorOptions.SwaggerDocs.TryGetValue(documentName, out var docInfo))
            {
                if (this.TryCreateFallbackSwaggerGenerator(documentName, out var fallbackGenerator))
                {
                    return await fallbackGenerator.GetSwaggerAsync(documentName, host, basePath).ConfigureAwait(false);
                }

                throw new UnknownSwaggerDocument(documentName, this.GetKnownDocumentNames());
            }

            var swaggerGenOptions = this.TryResolveSwaggerGeneratorOptions();
            var requiresAsyncPipeline = (swaggerGenOptions != null && swaggerGenOptions.DocumentAsyncFilters.Count > 0)
                || this.generatorOptions.MergeNonODataEndpoints;
            if (!requiresAsyncPipeline)
            {
                return this.GetSwagger(documentName, host, basePath);
            }

            var (odataRoute, apiInfo) = docInfo;
            if (!this.TryResolveEdmModel(odataRoute, out var edmModel))
            {
                throw new UnknownODataEdm(odataRoute, this.generatorOptions.EdmModels.Select(d => d.Key));
            }

            var endpointDataSource = this.serviceProvider.GetService<EndpointDataSource>();
            var normalizedRoute = ODataEndpointPathProvider.NormalizePrefix(odataRoute);
            var globalMaxTop = this.ResolveGlobalMaxTop();

            if (!this.generatorOptions.EnableDocumentCaching)
            {
                return await this.BuildOpenApiDocumentAsync(documentName, edmModel, normalizedRoute, apiInfo, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath).ConfigureAwait(false);
            }

            var cacheKey = ODataSwaggerDocumentCache.CreateKey(documentName, host, basePath, normalizedRoute);
            var fingerprint = ODataSwaggerDocumentCache.ComputeOptionsFingerprint(
                this.generatorOptions,
                this.queryOptionsSettings,
                apiInfo,
                swaggerGenOptions,
                includeAsyncFilters: true,
                globalMaxTop);

            return await this.documentCache.GetOrCreateAsync(
                cacheKey,
                edmModel,
                endpointDataSource,
                fingerprint,
                () => this.BuildOpenApiDocumentAsync(documentName, edmModel, normalizedRoute, apiInfo, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath)).ConfigureAwait(false);
        }

        private OpenApiDocument BuildOpenApiDocument(
            string documentName,
            IEdmModel model,
            string normalizedRoutePrefix,
            OpenApiInfo info,
            EndpointDataSource? endpointDataSource,
            SwaggerGeneratorOptions? swaggerGenOptions,
            int? globalMaxTop,
            string? host,
            string? basePath)
        {
            var document = this.CreateBaseOpenApiDocument(documentName, model, normalizedRoutePrefix, info, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath);

            if (this.generatorOptions.MergeNonODataEndpoints)
            {
                NonODataDocumentMerger.Merge(document, documentName, info, swaggerGenOptions, this.serviceProvider, host, basePath);
            }

            this.ApplyDocumentFilters(document, documentName, swaggerGenOptions);
            return document;
        }

        private async Task<OpenApiDocument> BuildOpenApiDocumentAsync(
            string documentName,
            IEdmModel model,
            string normalizedRoutePrefix,
            OpenApiInfo info,
            EndpointDataSource? endpointDataSource,
            SwaggerGeneratorOptions? swaggerGenOptions,
            int? globalMaxTop,
            string? host,
            string? basePath)
        {
            var document = this.CreateBaseOpenApiDocument(documentName, model, normalizedRoutePrefix, info, endpointDataSource, swaggerGenOptions, globalMaxTop, host, basePath);

            if (this.generatorOptions.MergeNonODataEndpoints)
            {
                await NonODataDocumentMerger.MergeAsync(document, documentName, info, swaggerGenOptions, this.serviceProvider, host, basePath).ConfigureAwait(false);
            }

            if (swaggerGenOptions != null && (swaggerGenOptions.DocumentFilters.Count > 0 || swaggerGenOptions.DocumentAsyncFilters.Count > 0))
            {
                var filterContext = this.CreateDocumentFilterContext(documentName);
                ApplySyncDocumentFilters(document, swaggerGenOptions, filterContext);

                foreach (var asyncFilter in swaggerGenOptions.DocumentAsyncFilters)
                {
                    await asyncFilter.ApplyAsync(document, filterContext, default).ConfigureAwait(false);
                }
            }

            return document;
        }

        private OpenApiDocument CreateBaseOpenApiDocument(
            string documentName,
            IEdmModel model,
            string normalizedRoutePrefix,
            OpenApiInfo info,
            EndpointDataSource? endpointDataSource,
            SwaggerGeneratorOptions? swaggerGenOptions,
            int? globalMaxTop,
            string? host,
            string? basePath)
        {
            var serviceRoot = ODataServerUrlBuilder.BuildServiceRoot(host, basePath, normalizedRoutePrefix);

            var innerPathProvider = endpointDataSource != null
                ? this.documentCache.GetOrCreatePathProvider(model, endpointDataSource, normalizedRoutePrefix)
                : null;

            var settings = new OpenApiConvertSettings
            {
                ServiceRoot = serviceRoot,
                PathProvider = SafeODataPathProvider.Wrap(innerPathProvider),
                EnableKeyAsSegment = false,
                EnableUnqualifiedCall = false,
                EnableOperationId = true,
                EnableOperationPath = true,
                EnableOperationImportPath = true,
                EnableNavigationPropertyPath = true,
                EnableDollarCountPath = true,
                EnableODataTypeCast = true,
                AddEnumDescriptionExtension = true,
                ShowSchemaExamples = true,
                ShowExternalDocs = true,
                PrefixEntityTypeNameBeforeKey = true,
                UseSuccessStatusCodeRange = false
            };

            this.generatorOptions.ConfigureOpenApiConvertSettings?.Invoke(settings);
            settings.PathProvider = SafeODataPathProvider.Wrap(settings.PathProvider);

            var document = model.ConvertToOpenApi(settings);

            if (endpointDataSource != null
                && innerPathProvider != null
                && this.logger != null
                && !innerPathProvider.GetPaths(model, settings).Any())
            {
                this.LogMissingODataEndpointsWarning(documentName, normalizedRoutePrefix, endpointDataSource);
            }

            // Clone OpenApiInfo so document filters mutating swaggerDoc.Info cannot corrupt generator options or cache keys.
            document.Info = info != null ? new OpenApiInfo(info) : new OpenApiInfo();
            document.Servers =
            [
                new OpenApiServer
                {
                    Url = ODataServerUrlBuilder.BuildServerUrl(host, basePath, normalizedRoutePrefix)
                }
            ];

            ODataEndpointMetadataEnricher.ApplySecurityConfiguration(document, swaggerGenOptions);

            Dictionary<string, ODataQueryEndpointPolicy>? endpointPolicies = null;
            if (endpointDataSource != null)
            {
                endpointPolicies = ODataEndpointMetadataEnricher.EnrichFromEndpoints(
                    document,
                    endpointDataSource,
                    normalizedRoutePrefix,
                    this.generatorOptions.XmlDocumentationPaths,
                    CreateDefaultOperation,
                    ExtractKnownPathParameters);
            }

            ODataQueryOptionsApplier.Apply(
                document,
                this.queryOptionsSettings,
                model,
                endpointPolicies,
                globalMaxTop,
                this.generatorOptions.UseComponentQueryParameters,
                reconcileExistingParameters: true);

            if (this.generatorOptions.GenerateAdditionalODataPaths)
            {
                AddMissingODataPaths(document, model);
            }

            return document;
        }

        private int? ResolveGlobalMaxTop()
        {
            var odataOptions = this.serviceProvider.GetService<IOptions<ODataOptions>>()?.Value;
            return odataOptions?.QueryConfigurations?.MaxTop;
        }

        private void LogMissingODataEndpointsWarning(
            string documentName,
            string normalizedRoutePrefix,
            EndpointDataSource endpointDataSource)
        {
            if (this.logger == null)
            {
                return;
            }

            var discoveredPrefixes = endpointDataSource.Endpoints
                .Select(e => e.Metadata.GetMetadata<IODataRoutingMetadata>())
                .Where(m => m != null)
                .Select(m => ODataEndpointPathProvider.NormalizePrefix(m?.Prefix))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Length == 0 ? "<root>" : p)
                .ToList();

            var displayPrefix = normalizedRoutePrefix.Length == 0 ? "<root>" : normalizedRoutePrefix;

            if (discoveredPrefixes.Count > 0)
            {
                LogNoMatchingEndpointsWithDiscoveredPrefixes(
                    this.logger,
                    documentName,
                    displayPrefix,
                    string.Join(", ", discoveredPrefixes),
                    null);
            }
            else
            {
                LogNoODataEndpointsFound(this.logger, documentName, displayPrefix, null);
            }
        }

        private void ApplyDocumentFilters(
            OpenApiDocument document,
            string documentName,
            SwaggerGeneratorOptions? swaggerGenOptions)
        {
            if (swaggerGenOptions == null || swaggerGenOptions.DocumentFilters.Count == 0)
            {
                return;
            }

            var filterContext = this.CreateDocumentFilterContext(documentName);
            ApplySyncDocumentFilters(document, swaggerGenOptions, filterContext);
        }

        private static void ApplySyncDocumentFilters(
            OpenApiDocument document,
            SwaggerGeneratorOptions swaggerGenOptions,
            DocumentFilterContext filterContext)
        {
            foreach (var filter in swaggerGenOptions.DocumentFilters)
            {
                if (filter is ODataQueryOptionsDocumentFilter)
                {
                    continue;
                }

                filter.Apply(document, filterContext);
            }
        }

        private DocumentFilterContext CreateDocumentFilterContext(string documentName)
        {
            var apiDescriptionsProvider = this.serviceProvider.GetService<IApiDescriptionGroupCollectionProvider>();
            var apiDescriptions = apiDescriptionsProvider?.ApiDescriptionGroups.Items
                .SelectMany(group => group.Items) ?? [];
            var schemaGenerator = this.serviceProvider.GetService<ISchemaGenerator>();
            var schemaRepository = new SchemaRepository(documentName);
            return new DocumentFilterContext(apiDescriptions, schemaGenerator, schemaRepository);
        }

        private bool TryCreateFallbackSwaggerGenerator(string documentName, out SwaggerGenerator generator)
        {
            var swaggerGenOptions = this.TryResolveSwaggerGeneratorOptions();
            if (swaggerGenOptions != null && swaggerGenOptions.SwaggerDocs.ContainsKey(documentName))
            {
                var apiDescriptionsProvider = this.serviceProvider.GetService<IApiDescriptionGroupCollectionProvider>();
                var schemaGenerator = this.serviceProvider.GetService<ISchemaGenerator>();
                if (apiDescriptionsProvider != null && schemaGenerator != null)
                {
                    var authSchemeProvider = this.serviceProvider.GetService<IAuthenticationSchemeProvider>();
                    generator = authSchemeProvider != null
                        ? new SwaggerGenerator(swaggerGenOptions, apiDescriptionsProvider, schemaGenerator, authSchemeProvider)
                        : new SwaggerGenerator(swaggerGenOptions, apiDescriptionsProvider, schemaGenerator);
                    return true;
                }
            }

            generator = null!;
            return false;
        }

        private IEnumerable<string> GetKnownDocumentNames()
        {
            var swaggerGenOptions = this.TryResolveSwaggerGeneratorOptions();
            if (swaggerGenOptions == null || swaggerGenOptions.SwaggerDocs.Count == 0)
            {
                return this.generatorOptions.SwaggerDocs.Keys;
            }

            return this.generatorOptions.SwaggerDocs.Keys
                .Concat(swaggerGenOptions.SwaggerDocs.Keys)
                .Distinct(StringComparer.Ordinal);
        }

        private SwaggerGeneratorOptions? TryResolveSwaggerGeneratorOptions()
        {
            // Swashbuckle's ConfigureSwaggerGeneratorOptions requires IWebHostEnvironment; fall back to SwaggerGenOptions in minimal DI containers.
            if (this.serviceProvider.GetService<IWebHostEnvironment>() != null)
            {
                return this.serviceProvider.GetService<IOptions<SwaggerGeneratorOptions>>()?.Value;
            }

            var genOptions = this.serviceProvider.GetService<IOptions<SwaggerGenOptions>>()?.Value;
            if (genOptions == null)
            {
                return null;
            }

            var resolved = new SwaggerGeneratorOptions
            {
                SwaggerDocs = new Dictionary<string, OpenApiInfo>(genOptions.SwaggerGeneratorOptions.SwaggerDocs)
            };

            foreach (var scheme in genOptions.SwaggerGeneratorOptions.SecuritySchemes)
            {
                resolved.SecuritySchemes[scheme.Key] = scheme.Value;
            }

            foreach (var requirement in genOptions.SwaggerGeneratorOptions.SecurityRequirements)
            {
                resolved.SecurityRequirements.Add(requirement);
            }

            foreach (var filter in genOptions.SwaggerGeneratorOptions.DocumentFilters)
            {
                resolved.DocumentFilters.Add(filter);
            }

            foreach (var filter in genOptions.SwaggerGeneratorOptions.DocumentAsyncFilters)
            {
                resolved.DocumentAsyncFilters.Add(filter);
            }

            foreach (var descriptor in genOptions.DocumentFilterDescriptors)
            {
                if (descriptor.Type == typeof(ODataQueryOptionsDocumentFilter))
                {
                    continue;
                }

                var instance = descriptor.FilterInstance
                    ?? ActivatorUtilities.CreateInstance(this.serviceProvider, descriptor.Type, descriptor.Arguments ?? []);
                if (instance is IDocumentFilter filter)
                {
                    resolved.DocumentFilters.Add(filter);
                }

                if (instance is IDocumentAsyncFilter asyncFilter)
                {
                    resolved.DocumentAsyncFilters.Add(asyncFilter);
                }
            }

            return resolved;
        }

        private bool TryResolveEdmModel(string odataRoute, out IEdmModel edmModel)
        {
            if (this.generatorOptions.EdmModels.TryGetValue(odataRoute, out var directModel))
            {
                edmModel = directModel;
                return true;
            }

            var normalizedRoute = ODataEndpointPathProvider.NormalizePrefix(odataRoute);
            foreach (var entry in this.generatorOptions.EdmModels)
            {
                if (string.Equals(ODataEndpointPathProvider.NormalizePrefix(entry.Key), normalizedRoute, StringComparison.OrdinalIgnoreCase))
                {
                    edmModel = entry.Value;
                    return true;
                }
            }

            edmModel = null!;
            return false;
        }

        private static void AddMissingODataPaths(OpenApiDocument document, IEdmModel model)
        {
            if (document.Paths == null || model.EntityContainer == null)
            {
                return;
            }

            var usedOperationIds = CollectExistingOperationIds(document);
            var pathsToAdd = new Dictionary<string, OpenApiPathItem>(StringComparer.OrdinalIgnoreCase);

            foreach (var entitySet in model.EntityContainer.EntitySets())
            {
                var entityType = entitySet.EntityType;
                foreach (var (matchedPath, matchedPathItem) in FindEntityByKeyPaths(document, entitySet.Name))
                {
                    AddEntitySupplementalPaths(
                        pathsToAdd,
                        document,
                        entitySet.Name,
                        entityType,
                        matchedPath,
                        matchedPathItem,
                        usedOperationIds);
                }
            }

            foreach (var singleton in model.EntityContainer.Singletons())
            {
                var singletonPath = $"/{singleton.Name}";
                if (document.Paths.TryGetValue(singletonPath, out var singletonPathItem) && singletonPathItem != null)
                {
                    AddEntitySupplementalPaths(
                        pathsToAdd,
                        document,
                        singleton.Name,
                        singleton.EntityType,
                        singletonPath,
                        singletonPathItem,
                        usedOperationIds);
                }
            }

            foreach (var kvp in pathsToAdd)
            {
                if (!document.Paths.ContainsKey(kvp.Key))
                {
                    document.Paths.Add(kvp.Key, kvp.Value);
                }
            }
        }

        private static IEnumerable<(string Path, IOpenApiPathItem PathItem)> FindEntityByKeyPaths(
            OpenApiDocument document,
            string entitySetName)
        {
            var parenPrefix = $"/{entitySetName}(";
            var segmentPrefix = $"/{entitySetName}/{{";

            foreach (var kvp in document.Paths)
            {
                if (kvp.Value == null)
                {
                    continue;
                }

                var path = kvp.Key;
                if (path.StartsWith(parenPrefix, StringComparison.OrdinalIgnoreCase)
                    && path.EndsWith(')')
                    && path.IndexOf('/', parenPrefix.Length) < 0)
                {
                    yield return (path, kvp.Value);
                }
                else if (path.StartsWith(segmentPrefix, StringComparison.OrdinalIgnoreCase)
                    && path.EndsWith('}')
                    && path.IndexOf('/', segmentPrefix.Length) < 0)
                {
                    yield return (path, kvp.Value);
                }
            }
        }

        private static void AddEntitySupplementalPaths(
            Dictionary<string, OpenApiPathItem> paths,
            OpenApiDocument document,
            string sourceName,
            IEdmEntityType entityType,
            string basePath,
            IOpenApiPathItem basePathItem,
            HashSet<string> usedOperationIds)
        {
            var knownPathParams = ExtractKnownPathParameters(basePathItem);

            AddPropertyAccessPaths(paths, document, sourceName, entityType, basePath, knownPathParams, usedOperationIds);

            if (entityType.HasStream)
            {
                AddEntityValuePath(paths, document, sourceName, basePath, knownPathParams, usedOperationIds);
            }

            AddNavigationReferencePaths(paths, document, sourceName, entityType, basePath, knownPathParams, usedOperationIds);
        }

        private static void AddPropertyAccessPaths(
            Dictionary<string, OpenApiPathItem> paths,
            OpenApiDocument document,
            string sourceName,
            IEdmEntityType entityType,
            string basePath,
            IReadOnlyDictionary<string, IOpenApiParameter> knownPathParams,
            HashSet<string> usedOperationIds)
        {
            foreach (var property in entityType.StructuralProperties())
            {
                var propertyPath = $"{basePath}/{property.Name}";
                if (!document.Paths.ContainsKey(propertyPath) && !paths.ContainsKey(propertyPath))
                {
                    var getOperation = new OpenApiOperation
                    {
                        Summary = $"Get {property.Name} property value",
                        OperationId = AllocateUniqueOperationId(usedOperationIds, $"Get{sourceName}{property.Name}"),
                        Responses = new OpenApiResponses
                        {
                            ["200"] = new OpenApiResponse
                            {
                                Description = "Success",
                                Content = new Dictionary<string, IOpenApiMediaType>
                                {
                                    ["application/json"] = new OpenApiMediaType
                                    {
                                        Schema = CreateSchemaForEdmType(property.Type, document, [])
                                    }
                                }
                            }
                        }
                    };

                    EnsurePathParameters(getOperation, propertyPath, knownPathParams);

                    var pathItem = new OpenApiPathItem
                    {
                        Operations = new Dictionary<HttpMethod, OpenApiOperation>
                        {
                            [HttpMethod.Get] = getOperation
                        }
                    };

                    paths[propertyPath] = pathItem;
                }

                // OData $value applies only to primitive, enum, and stream properties (not complex or collection types).
                if (!property.Type.IsComplex() && !property.Type.IsCollection())
                {
                    var valuePath = $"{propertyPath}/$value";
                    if (!document.Paths.ContainsKey(valuePath) && !paths.ContainsKey(valuePath))
                    {
                        var valueOperation = new OpenApiOperation
                        {
                            Summary = $"Get raw {property.Name} value",
                            OperationId = AllocateUniqueOperationId(usedOperationIds, $"Get{sourceName}{property.Name}Value"),
                            Responses = new OpenApiResponses
                            {
                                ["200"] = new OpenApiResponse
                                {
                                    Description = "Raw property value",
                                    Content = new Dictionary<string, IOpenApiMediaType>
                                    {
                                        ["text/plain"] = new OpenApiMediaType
                                        {
                                            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                                        }
                                    }
                                }
                            }
                        };

                        EnsurePathParameters(valueOperation, valuePath, knownPathParams);

                        var valuePathItem = new OpenApiPathItem
                        {
                            Operations = new Dictionary<HttpMethod, OpenApiOperation>
                            {
                                [HttpMethod.Get] = valueOperation
                            }
                        };

                        paths[valuePath] = valuePathItem;
                    }
                }
            }
        }

        private static void AddEntityValuePath(
            Dictionary<string, OpenApiPathItem> paths,
            OpenApiDocument document,
            string sourceName,
            string basePath,
            IReadOnlyDictionary<string, IOpenApiParameter> knownPathParams,
            HashSet<string> usedOperationIds)
        {
            var valuePath = $"{basePath}/$value";
            if (document.Paths.ContainsKey(valuePath) || paths.ContainsKey(valuePath))
            {
                return;
            }

            var getOperation = new OpenApiOperation
            {
                Summary = $"Get raw {sourceName} media content",
                OperationId = AllocateUniqueOperationId(usedOperationIds, $"Get{sourceName}Value"),
                Responses = new OpenApiResponses
                {
                    ["200"] = new OpenApiResponse
                    {
                        Description = "Raw media entity stream",
                        Content = new Dictionary<string, IOpenApiMediaType>
                        {
                            ["application/octet-stream"] = new OpenApiMediaType
                            {
                                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
                            }
                        }
                    }
                }
            };

            EnsurePathParameters(getOperation, valuePath, knownPathParams);

            paths[valuePath] = new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation>
                {
                    [HttpMethod.Get] = getOperation
                }
            };
        }

        private static void AddNavigationReferencePaths(
            Dictionary<string, OpenApiPathItem> paths,
            OpenApiDocument document,
            string sourceName,
            IEdmEntityType entityType,
            string basePath,
            IReadOnlyDictionary<string, IOpenApiParameter> knownPathParams,
            HashSet<string> usedOperationIds)
        {
            foreach (var navProperty in entityType.NavigationProperties())
            {
                var refPath = $"{basePath}/{navProperty.Name}/$ref";
                if (document.Paths.ContainsKey(refPath) || paths.ContainsKey(refPath))
                {
                    continue;
                }

                var isCollection = navProperty.TargetMultiplicity() == EdmMultiplicity.Many;
                var operations = new Dictionary<HttpMethod, OpenApiOperation>();

                var getOp = new OpenApiOperation
                {
                    Summary = $"Get {navProperty.Name} reference",
                    OperationId = AllocateUniqueOperationId(usedOperationIds, $"Get{sourceName}{navProperty.Name}Ref"),
                    Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse
                        {
                            Description = "Navigation reference",
                            Content = new Dictionary<string, IOpenApiMediaType>
                            {
                                ["application/json"] = new OpenApiMediaType
                                {
                                    Schema = isCollection
                                        ? CreateODataIdReferenceCollectionSchema()
                                        : CreateODataIdReferenceSchema()
                                }
                            }
                        }
                    }
                };
                EnsurePathParameters(getOp, refPath, knownPathParams);
                operations[HttpMethod.Get] = getOp;

                if (isCollection)
                {
                    var postOp = new OpenApiOperation
                    {
                        Summary = $"Add {navProperty.Name} reference",
                        OperationId = AllocateUniqueOperationId(usedOperationIds, $"Create{sourceName}{navProperty.Name}Ref"),
                        RequestBody = CreateODataIdRequestBody(),
                        Responses = new OpenApiResponses
                        {
                            ["204"] = new OpenApiResponse { Description = "Reference added" }
                        }
                    };
                    EnsurePathParameters(postOp, refPath, knownPathParams);
                    operations[HttpMethod.Post] = postOp;
                }
                else
                {
                    var putOp = new OpenApiOperation
                    {
                        Summary = $"Update {navProperty.Name} reference",
                        OperationId = AllocateUniqueOperationId(usedOperationIds, $"Update{sourceName}{navProperty.Name}Ref"),
                        RequestBody = CreateODataIdRequestBody(),
                        Responses = new OpenApiResponses
                        {
                            ["204"] = new OpenApiResponse { Description = "Reference updated" }
                        }
                    };
                    EnsurePathParameters(putOp, refPath, knownPathParams);
                    operations[HttpMethod.Put] = putOp;
                }

                var deleteOp = new OpenApiOperation
                {
                    Summary = $"Delete {navProperty.Name} reference",
                    OperationId = AllocateUniqueOperationId(usedOperationIds, $"Delete{sourceName}{navProperty.Name}Ref"),
                    Responses = new OpenApiResponses
                    {
                        ["204"] = new OpenApiResponse { Description = "Reference deleted" }
                    }
                };
                EnsurePathParameters(deleteOp, refPath, knownPathParams);
                if (isCollection)
                {
                    var deleteParams = deleteOp.Parameters ??= [];
                    deleteParams.Add(new OpenApiParameter
                    {
                        Name = "$id",
                        In = ParameterLocation.Query,
                        Description = "The URI identifying the related entity to remove.",
                        Required = false,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri" }
                    });
                }

                operations[HttpMethod.Delete] = deleteOp;

                paths[refPath] = new OpenApiPathItem { Operations = operations };
            }
        }

        private static OpenApiRequestBody CreateODataIdRequestBody() => new()
        {
            Required = true,
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = CreateODataIdReferenceSchema()
                }
            }
        };

        private static OpenApiSchema CreateODataIdReferenceSchema() => new()
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["@odata.id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri" }
            },
            Required = new HashSet<string> { "@odata.id" }
        };

        private static OpenApiSchema CreateODataIdReferenceCollectionSchema() => new()
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["value"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = CreateODataIdReferenceSchema()
                }
            }
        };

        private static IOpenApiSchema CreateSchemaForEdmType(
            IEdmTypeReference edmType,
            OpenApiDocument document,
            HashSet<IEdmStructuredType> visited)
        {
            if (edmType.IsCollection())
            {
                var elementType = edmType.AsCollection().ElementType();
                return new OpenApiSchema
                {
                    Type = ApplyNullability(JsonSchemaType.Array, edmType.IsNullable),
                    Items = CreateSchemaForEdmType(elementType, document, visited)
                };
            }

            if (edmType.IsEnum())
            {
                var enumType = edmType.AsEnum().EnumDefinition();
                var enumName = enumType.FullName();
                if (!edmType.IsNullable
                    && document.Components?.Schemas != null
                    && document.Components.Schemas.ContainsKey(enumName))
                {
                    return new OpenApiSchemaReference(enumName, document);
                }

                var enumValues = new List<JsonNode>();
                foreach (var member in enumType.Members)
                {
                    var node = JsonValue.Create(member.Name);
                    if (node != null)
                    {
                        enumValues.Add(node);
                    }
                }

                return new OpenApiSchema
                {
                    Type = ApplyNullability(JsonSchemaType.String, edmType.IsNullable),
                    Enum = enumValues
                };
            }

            if (edmType.IsComplex())
            {
                var complexType = edmType.AsComplex().ComplexDefinition();
                var complexName = complexType.FullName();
                if (!edmType.IsNullable
                    && document.Components?.Schemas != null
                    && document.Components.Schemas.ContainsKey(complexName))
                {
                    return new OpenApiSchemaReference(complexName, document);
                }

                var schema = new OpenApiSchema
                {
                    Type = ApplyNullability(JsonSchemaType.Object, edmType.IsNullable)
                };

                if (visited.Add(complexType))
                {
                    var props = new Dictionary<string, IOpenApiSchema>();
                    foreach (var prop in complexType.StructuralProperties())
                    {
                        props[prop.Name] = CreateSchemaForEdmType(prop.Type, document, visited);
                    }

                    if (props.Count > 0)
                    {
                        schema.Properties = props;
                    }

                    visited.Remove(complexType);
                }

                return schema;
            }

            return new OpenApiSchema
            {
                Type = ApplyNullability(ConvertEdmTypeToOpenApiType(edmType), edmType.IsNullable),
                Format = ConvertEdmTypeToOpenApiFormat(edmType)
            };
        }

        private static JsonSchemaType ApplyNullability(JsonSchemaType baseType, bool isNullable) =>
            isNullable ? baseType | JsonSchemaType.Null : baseType;

#pragma warning disable IDE0072

        private static JsonSchemaType ConvertEdmTypeToOpenApiType(IEdmTypeReference edmType)
        {
            if (edmType.IsCollection())
            {
                return JsonSchemaType.Array;
            }

            return edmType.PrimitiveKind() switch
            {
                EdmPrimitiveTypeKind.Boolean => JsonSchemaType.Boolean,
                EdmPrimitiveTypeKind.Byte => JsonSchemaType.Integer,
                EdmPrimitiveTypeKind.SByte => JsonSchemaType.Integer,
                EdmPrimitiveTypeKind.Int16 => JsonSchemaType.Integer,
                EdmPrimitiveTypeKind.Int32 => JsonSchemaType.Integer,
                EdmPrimitiveTypeKind.Int64 => JsonSchemaType.Integer,
                EdmPrimitiveTypeKind.Single => JsonSchemaType.Number,
                EdmPrimitiveTypeKind.Double => JsonSchemaType.Number,
                EdmPrimitiveTypeKind.Decimal => JsonSchemaType.Number,
                EdmPrimitiveTypeKind.String => JsonSchemaType.String,
                EdmPrimitiveTypeKind.Date => JsonSchemaType.String,
                EdmPrimitiveTypeKind.DateTimeOffset => JsonSchemaType.String,
                EdmPrimitiveTypeKind.TimeOfDay => JsonSchemaType.String,
                EdmPrimitiveTypeKind.Duration => JsonSchemaType.String,
                EdmPrimitiveTypeKind.Guid => JsonSchemaType.String,
                EdmPrimitiveTypeKind.Binary => JsonSchemaType.String,
                EdmPrimitiveTypeKind.Stream => JsonSchemaType.String,
                _ => JsonSchemaType.Object
            };
        }

        private static string? ConvertEdmTypeToOpenApiFormat(IEdmTypeReference edmType)
        {
            if (edmType.IsCollection())
            {
                return null;
            }

            return edmType.PrimitiveKind() switch
            {
                EdmPrimitiveTypeKind.Byte => "uint8",
                EdmPrimitiveTypeKind.SByte => "int8",
                EdmPrimitiveTypeKind.Int16 => "int16",
                EdmPrimitiveTypeKind.Int32 => "int32",
                EdmPrimitiveTypeKind.Int64 => "int64",
                EdmPrimitiveTypeKind.Single => "float",
                EdmPrimitiveTypeKind.Double => "double",
                EdmPrimitiveTypeKind.Decimal => "decimal",
                EdmPrimitiveTypeKind.Date => "date",
                EdmPrimitiveTypeKind.DateTimeOffset => "date-time",
                EdmPrimitiveTypeKind.TimeOfDay => "time",
                EdmPrimitiveTypeKind.Duration => "duration",
                EdmPrimitiveTypeKind.Guid => "uuid",
                EdmPrimitiveTypeKind.Binary => "base64",
                EdmPrimitiveTypeKind.Stream => "binary",
                _ => null
            };
        }

#pragma warning restore IDE0072

        private static Dictionary<string, IOpenApiParameter> ExtractKnownPathParameters(IOpenApiPathItem pathItem)
        {
            var known = new Dictionary<string, IOpenApiParameter>(StringComparer.Ordinal);

            if (pathItem.Parameters != null)
            {
                foreach (var param in pathItem.Parameters)
                {
                    if (param.In == ParameterLocation.Path && !string.IsNullOrEmpty(param.Name))
                    {
                        known[param.Name] = param;
                    }
                }
            }

            if (pathItem.Operations != null)
            {
                foreach (var op in pathItem.Operations.Values)
                {
                    if (op?.Parameters == null)
                    {
                        continue;
                    }

                    foreach (var param in op.Parameters)
                    {
                        if (param.In == ParameterLocation.Path && !string.IsNullOrEmpty(param.Name) && !known.ContainsKey(param.Name))
                        {
                            known[param.Name] = param;
                        }
                    }
                }
            }

            return known;
        }

        private static void EnsurePathParameters(
            OpenApiOperation operation,
            string pathTemplate,
            IReadOnlyDictionary<string, IOpenApiParameter>? knownPathParams)
        {
            var templateNames = ExtractTemplateParameterNames(pathTemplate);
            if (templateNames.Count == 0)
            {
                return;
            }

            var operationParameters = operation.Parameters ??= [];
            var existingNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var existing in operationParameters)
            {
                if (existing.In == ParameterLocation.Path && !string.IsNullOrEmpty(existing.Name))
                {
                    existingNames.Add(existing.Name);
                }
            }

            foreach (var paramName in templateNames)
            {
                if (existingNames.Contains(paramName))
                {
                    continue;
                }

                IOpenApiSchema schema = new OpenApiSchema { Type = JsonSchemaType.String };
                string? description = null;

                if (knownPathParams != null && knownPathParams.TryGetValue(paramName, out var known))
                {
                    if (known.Schema != null)
                    {
                        schema = known.Schema;
                    }

                    description = known.Description;
                }

                operationParameters.Add(new OpenApiParameter
                {
                    Name = paramName,
                    In = ParameterLocation.Path,
                    Description = description ?? $"The {paramName} key parameter.",
                    Required = true,
                    Schema = schema
                });

                existingNames.Add(paramName);
            }
        }

        private static List<string> ExtractTemplateParameterNames(string pathTemplate)
        {
            var names = new List<string>();
            var index = 0;

            while (index < pathTemplate.Length)
            {
                var open = pathTemplate.IndexOf('{', index);
                if (open < 0)
                {
                    break;
                }

                var close = pathTemplate.IndexOf('}', open + 1);
                if (close < 0)
                {
                    break;
                }

                var paramName = pathTemplate[(open + 1)..close].Trim();
                if (paramName.Length > 0 && !names.Contains(paramName))
                {
                    names.Add(paramName);
                }

                index = close + 1;
            }

            return names;
        }

        private static HashSet<string> CollectExistingOperationIds(OpenApiDocument document)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (document.Paths == null)
            {
                return ids;
            }

            foreach (var pathItem in document.Paths.Values)
            {
                if (pathItem?.Operations == null)
                {
                    continue;
                }

                foreach (var operation in pathItem.Operations.Values)
                {
                    if (!string.IsNullOrEmpty(operation?.OperationId))
                    {
                        ids.Add(operation.OperationId);
                    }
                }
            }

            return ids;
        }

        private static string AllocateUniqueOperationId(HashSet<string> usedOperationIds, string candidate)
        {
            if (usedOperationIds.Add(candidate))
            {
                return candidate;
            }

            var suffix = 2;
            while (true)
            {
                var numbered = $"{candidate}{suffix}";
                if (usedOperationIds.Add(numbered))
                {
                    return numbered;
                }

                suffix++;
            }
        }

        private static OpenApiOperation CreateDefaultOperation(
            HttpMethod operationType,
            string path,
            IReadOnlyDictionary<string, IOpenApiParameter> knownPathParams)
        {
            var operation = new OpenApiOperation
            {
                Summary = $"{operationType.Method} operation for {path}",
                Responses = new OpenApiResponses
                {
                    ["200"] = new OpenApiResponse { Description = "Success" }
                }
            };

            EnsurePathParameters(operation, path, knownPathParams);
            return operation;
        }

        private sealed class UnknownSwaggerDocument(string documentName, IEnumerable<string> knownDocuments) : InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "Unknown Swagger document - \"{0}\". Known Swagger documents: {1}",
                    documentName,
                    string.Join(",", knownDocuments.Select(d => "\"" + d + "\""))
                ))
        {
        }

        private sealed class UnknownODataEdm(string routeName, IEnumerable<string> knownRoutes) : InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "Unknown OData Edm route - \"{0}\". Known routes: {1}",
                    routeName,
                    string.Join(",", knownRoutes.Select(r => "\"" + r + "\""))
                ))
        {
        }
    }
}

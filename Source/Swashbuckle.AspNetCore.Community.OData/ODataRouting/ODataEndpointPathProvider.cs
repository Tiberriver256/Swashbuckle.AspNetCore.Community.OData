// -----------------------------------------------------------------------------
// <copyright file="ODataEndpointPathProvider.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OpenApi.OData;
using Microsoft.OpenApi.OData.Edm;

namespace Swashbuckle.AspNetCore.Community.OData.ODataRouting
{
    /// <summary>
    /// Provides OData paths from actual ASP.NET Core endpoint routing data.
    /// This captures real controller endpoints with their HTTP methods,
    /// enabling accurate OpenAPI generation that reflects the actual API surface.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="ODataEndpointPathProvider"/> class.
    /// </remarks>
    /// <param name="model">The EDM model.</param>
    /// <param name="endpointDataSource">The endpoint data source.</param>
    /// <param name="routePrefix">The route prefix (e.g., "odata", "v1").</param>
    public class ODataEndpointPathProvider(IEdmModel model, EndpointDataSource endpointDataSource, string routePrefix) : IODataPathProvider
    {
        private readonly IEdmModel modelValue = model ?? throw new ArgumentNullException(nameof(model));
        private readonly EndpointDataSource endpointDataSourceValue = endpointDataSource ?? throw new ArgumentNullException(nameof(endpointDataSource));
        private readonly string normalizedRoutePrefix = NormalizePrefix(routePrefix);
#if NET9_0_OR_GREATER
        private readonly System.Threading.Lock syncRoot = new();
#else
        private readonly object syncRoot = new();
#endif
        private CachedPathsSnapshot? cachedSnapshot;

        /// <inheritdoc/>
        public bool CanFilter(IEdmElement element) => true;

        /// <inheritdoc/>
        public IEnumerable<ODataPath> GetPaths(IEdmModel model, OpenApiConvertSettings settings)
        {
            var effectiveModel = model ?? this.modelValue;

            var snapshot = this.cachedSnapshot;
            if (snapshot != null && ReferenceEquals(snapshot.Model, effectiveModel) && !snapshot.ChangeToken.HasChanged)
            {
                return snapshot.Paths;
            }

            lock (this.syncRoot)
            {
                snapshot = this.cachedSnapshot;
                if (snapshot != null && ReferenceEquals(snapshot.Model, effectiveModel) && !snapshot.ChangeToken.HasChanged)
                {
                    return snapshot.Paths;
                }

                // Capture the change token before reading endpoints so concurrent updates invalidate the cache.
                var changeToken = this.endpointDataSourceValue.GetChangeToken();
                var collected = this.CollectPathsFromEndpoints(effectiveModel);
                this.cachedSnapshot = new CachedPathsSnapshot(effectiveModel, changeToken, collected);
                return collected;
            }
        }

        internal static string NormalizePrefix(string? prefix) =>
            string.IsNullOrWhiteSpace(prefix) ? string.Empty : prefix.Trim().Trim('/');

        internal static string RemovePrefixSegment(string rawText, string? prefix)
        {
            var normalizedPath = rawText.Trim();
            if (!normalizedPath.StartsWith('/'))
            {
                normalizedPath = "/" + normalizedPath.TrimStart('/');
            }

            var normalizedPrefix = NormalizePrefix(prefix);
            if (normalizedPrefix.Length == 0)
            {
                return normalizedPath;
            }

            var prefixSegment = "/" + normalizedPrefix;
            var comparison = StringComparison.OrdinalIgnoreCase;

            if (string.Equals(normalizedPath, prefixSegment, comparison) ||
                string.Equals(normalizedPath, prefixSegment + "/", comparison))
            {
                return "/";
            }

            var prefixWithTrailingSlash = prefixSegment + "/";
            if (normalizedPath.StartsWith(prefixWithTrailingSlash, comparison))
            {
                var remaining = normalizedPath[prefixWithTrailingSlash.Length..];
                return "/" + remaining.TrimStart('/');
            }

            return normalizedPath;
        }

        private List<ODataPath> CollectPathsFromEndpoints(IEdmModel effectiveModel)
        {
            var collectedPaths = new List<ODataPath>();
            var templateToPathDict = new Dictionary<string, ODataPath>(StringComparer.OrdinalIgnoreCase);

            foreach (var endpoint in this.endpointDataSourceValue.Endpoints)
            {
                var metadata = endpoint.Metadata.GetMetadata<IODataRoutingMetadata>();
                if (metadata == null)
                {
                    continue;
                }

                var endpointPrefix = NormalizePrefix(metadata.Prefix);
                if (!string.Equals(endpointPrefix, this.normalizedRoutePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (endpoint is not RouteEndpoint routeEndpoint)
                {
                    continue;
                }

                var routeTemplate = ExtractRouteTemplate(routeEndpoint, endpointPrefix);
                if (string.IsNullOrEmpty(routeTemplate))
                {
                    continue;
                }

                var httpMethods = GetNormalizedHttpMethods(endpoint);

                if (templateToPathDict.TryGetValue(routeTemplate, out var existingPath))
                {
                    AddHttpMethods(existingPath, httpMethods);
                    continue;
                }

                var path = TranslatePathTemplate(metadata.Template, effectiveModel);
                if (path == null || !SafeODataPathProvider.IsSafePath(path))
                {
                    continue;
                }

                path.PathTemplate = routeTemplate;
                AddHttpMethods(path, httpMethods);

                collectedPaths.Add(path);
                templateToPathDict[routeTemplate] = path;
            }

            return collectedPaths;
        }

        private static string? ExtractRouteTemplate(RouteEndpoint routeEndpoint, string prefix)
        {
            var rawText = routeEndpoint.RoutePattern.RawText;
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return null;
            }

            return RemovePrefixSegment(rawText, prefix);
        }

        private static List<string> GetNormalizedHttpMethods(Endpoint endpoint)
        {
            var httpMethodMetadata = endpoint.Metadata.GetMetadata<HttpMethodMetadata>();
            var result = new List<string>();

            if (httpMethodMetadata != null)
            {
                foreach (var method in httpMethodMetadata.HttpMethods)
                {
                    if (!string.IsNullOrWhiteSpace(method))
                    {
                        var normalized = method.Trim().ToUpperInvariant();
                        if (!result.Contains(normalized))
                        {
                            result.Add(normalized);
                        }
                    }
                }
            }

            if (result.Count == 0)
            {
                result.Add("GET");
            }

            return result;
        }

        private static void AddHttpMethods(ODataPath path, List<string> httpMethods)
        {
            foreach (var method in httpMethods)
            {
                path.HttpMethods.Add(method);
            }
        }

        private static ODataPath? TranslatePathTemplate(ODataPathTemplate? template, IEdmModel model)
        {
            if (template == null || template.Count == 0)
            {
                return null;
            }

            var segments = new List<ODataSegment>(template.Count);

            foreach (var segment in template)
            {
                if (!TryTranslateSegment(segment, model, segments))
                {
                    return null;
                }
            }

            return segments.Count > 0 ? new ODataPath(segments) : null;
        }

        private static bool TryTranslateSegment(ODataSegmentTemplate segment, IEdmModel model, List<ODataSegment> segments)
        {
            switch (segment)
            {
                case EntitySetSegmentTemplate entitySet:
                    segments.Add(new ODataNavigationSourceSegment(entitySet.Segment.EntitySet));
                    return true;

                case SingletonSegmentTemplate singleton:
                    segments.Add(new ODataNavigationSourceSegment(singleton.Singleton));
                    return true;

                case KeySegmentTemplate key:
                    segments.Add(new ODataKeySegment(key.EntityType, key.KeyMappings));
                    return true;

                case CastSegmentTemplate cast when cast.ExpectedType is IEdmEntityType entityType:
                    segments.Add(new ODataTypeCastSegment(entityType, model));
                    return true;

                case NavigationSegmentTemplate navigation:
                    segments.Add(new ODataNavigationPropertySegment(navigation.Segment.NavigationProperty));
                    return true;

                case NavigationLinkSegmentTemplate navLink:
                    segments.Add(new ODataNavigationPropertySegment(navLink.NavigationProperty));
                    if (navLink.Key != null)
                    {
                        segments.Add(new ODataKeySegment(navLink.Key.EntityType, navLink.Key.KeyMappings));
                    }

                    segments.Add(ODataRefSegment.Instance);
                    return true;

                case FunctionSegmentTemplate function:
                    segments.Add(function.ParameterMappings is { Count: > 0 }
                        ? new ODataOperationSegment(function.Function, function.ParameterMappings)
                        : new ODataOperationSegment(function.Function));
                    return true;

                case ActionSegmentTemplate action:
                    segments.Add(new ODataOperationSegment(action.Action));
                    return true;

                case FunctionImportSegmentTemplate funcImport:
                    segments.Add(funcImport.ParameterMappings is { Count: > 0 }
                        ? new ODataOperationImportSegment(funcImport.FunctionImport, funcImport.ParameterMappings)
                        : new ODataOperationImportSegment(funcImport.FunctionImport));
                    return true;

                case ActionImportSegmentTemplate actionImport:
                    segments.Add(new ODataOperationImportSegment(actionImport.ActionImport));
                    return true;

                case PropertySegmentTemplate property when property.Property.Type.IsComplex():
                    segments.Add(new ODataComplexPropertySegment(property.Property));
                    return true;

                case PropertySegmentTemplate property when property.Property.Type.IsStream():
                    segments.Add(new ODataStreamPropertySegment(property.Property.Name));
                    return true;

                case ValueSegmentTemplate when segments.Count > 0 && segments[^1].EntityType is { HasStream: true }:
                    segments.Add(new ODataStreamContentSegment());
                    return true;

                case CountSegmentTemplate:
                    segments.Add(new ODataDollarCountSegment());
                    return true;

                case MetadataSegmentTemplate:
                    segments.Add(new ODataMetadataSegment());
                    return true;

                default:
                    return false;
            }
        }

        private sealed record CachedPathsSnapshot(IEdmModel Model, IChangeToken ChangeToken, IReadOnlyList<ODataPath> Paths);
    }
}

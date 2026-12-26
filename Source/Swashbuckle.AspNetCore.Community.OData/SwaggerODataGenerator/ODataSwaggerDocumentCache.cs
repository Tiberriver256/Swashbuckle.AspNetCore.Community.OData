// -----------------------------------------------------------------------------
// <copyright file="ODataSwaggerDocumentCache.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator
{
    /// <summary>
    /// Thread-safe cache for generated OData OpenAPI documents and reusable
    /// <see cref="ODataEndpointPathProvider"/> instances, invalidated automatically
    /// when endpoints, EDM models, or options change.
    /// </summary>
    internal sealed class ODataSwaggerDocumentCache
    {
        private readonly ConcurrentDictionary<DocumentCacheKey, CachedDocumentEntry> documentEntries = new();
        private readonly ConcurrentDictionary<DocumentCacheKey, object> documentLocks = new();
        private readonly ConcurrentDictionary<string, CachedPathProviderEntry> pathProviders = new(StringComparer.OrdinalIgnoreCase);

        internal ODataEndpointPathProvider GetOrCreatePathProvider(
            IEdmModel model,
            EndpointDataSource endpointDataSource,
            string normalizedRoutePrefix)
        {
            if (this.pathProviders.TryGetValue(normalizedRoutePrefix, out var existing)
                && ReferenceEquals(existing.Model, model)
                && ReferenceEquals(existing.EndpointDataSource, endpointDataSource))
            {
                return existing.Provider;
            }

            var created = new ODataEndpointPathProvider(model, endpointDataSource, normalizedRoutePrefix);
            this.pathProviders[normalizedRoutePrefix] = new CachedPathProviderEntry(model, endpointDataSource, created);
            return created;
        }

        internal OpenApiDocument GetOrCreate(
            DocumentCacheKey key,
            IEdmModel model,
            EndpointDataSource? endpointDataSource,
            int optionsFingerprint,
            Func<OpenApiDocument> factory)
        {
            if (this.TryGetValidEntry(key, model, optionsFingerprint, out var cachedDocument))
            {
                return cachedDocument;
            }

            var keyLock = this.documentLocks.GetOrAdd(key, static _ => new object());
            lock (keyLock)
            {
                if (this.TryGetValidEntry(key, model, optionsFingerprint, out cachedDocument))
                {
                    return cachedDocument;
                }

                // Capture change token before building so any concurrent endpoint update invalidates the cached document.
                var changeToken = endpointDataSource?.GetChangeToken();
                var document = factory();
                this.documentEntries[key] = new CachedDocumentEntry(document, model, changeToken, optionsFingerprint);
                return document;
            }
        }

        internal async Task<OpenApiDocument> GetOrCreateAsync(
            DocumentCacheKey key,
            IEdmModel model,
            EndpointDataSource? endpointDataSource,
            int optionsFingerprint,
            Func<Task<OpenApiDocument>> factory)
        {
            if (this.TryGetValidEntry(key, model, optionsFingerprint, out var cachedDocument))
            {
                return cachedDocument;
            }

            var changeToken = endpointDataSource?.GetChangeToken();
            var document = await factory().ConfigureAwait(false);
            this.documentEntries[key] = new CachedDocumentEntry(document, model, changeToken, optionsFingerprint);
            return document;
        }

        internal static DocumentCacheKey CreateKey(
            string documentName,
            string? host,
            string? basePath,
            string normalizedRoutePrefix) => new(
                documentName,
                (host ?? string.Empty).Trim().ToUpperInvariant(),
                ODataEndpointPathProvider.NormalizePrefix(basePath).ToUpperInvariant(),
                normalizedRoutePrefix.ToUpperInvariant());

        internal static int ComputeOptionsFingerprint(
            SwaggerODataGeneratorOptions options,
            ODataQueryOptionsSettings querySettings,
            OpenApiInfo info,
            SwaggerGeneratorOptions? swaggerGenOptions,
            bool includeAsyncFilters,
            int? globalMaxTop = null)
        {
            var hash = new HashCode();
            hash.Add(options.GenerateAdditionalODataPaths);
            hash.Add(options.MergeNonODataEndpoints);
            hash.Add(options.UseComponentQueryParameters);
            hash.Add(options.ConfigureOpenApiConvertSettings);
            hash.Add(globalMaxTop);
            hash.Add(options.XmlDocumentationPaths.Count);
            foreach (var xmlPath in options.XmlDocumentationPaths)
            {
                hash.Add(xmlPath, StringComparer.Ordinal);
            }

            hash.Add(querySettings.EnableFilter);
            hash.Add(querySettings.EnableSelect);
            hash.Add(querySettings.EnableExpand);
            hash.Add(querySettings.EnableOrderBy);
            hash.Add(querySettings.EnableTop);
            hash.Add(querySettings.MaxTop);
            hash.Add(querySettings.DefaultTop);
            hash.Add(querySettings.EnableSkip);
            hash.Add(querySettings.EnableCount);
            hash.Add(querySettings.EnableSearch);
            hash.Add(querySettings.EnableFormat);
            hash.Add(querySettings.EnablePagination);
            hash.Add(querySettings.DeriveExamplesFromEdm);
            hash.Add(querySettings.FilterExample, StringComparer.Ordinal);
            hash.Add(querySettings.SelectExample, StringComparer.Ordinal);
            hash.Add(querySettings.ExpandExample, StringComparer.Ordinal);
            hash.Add(querySettings.OrderByExample, StringComparer.Ordinal);
            hash.Add(info?.Title, StringComparer.Ordinal);
            hash.Add(info?.Version, StringComparer.Ordinal);
            hash.Add(info?.Description, StringComparer.Ordinal);
            hash.Add(info?.Summary, StringComparer.Ordinal);

            if (swaggerGenOptions != null)
            {
                hash.Add(swaggerGenOptions.SecuritySchemes.Count);
                foreach (var schemeKey in swaggerGenOptions.SecuritySchemes.Keys)
                {
                    hash.Add(schemeKey, StringComparer.Ordinal);
                }

                hash.Add(swaggerGenOptions.SecurityRequirements.Count);

                hash.Add(swaggerGenOptions.DocumentFilters.Count);
                foreach (var filter in swaggerGenOptions.DocumentFilters)
                {
                    hash.Add(filter.GetType());
                }

                if (includeAsyncFilters)
                {
                    hash.Add(swaggerGenOptions.DocumentAsyncFilters.Count);
                    foreach (var filter in swaggerGenOptions.DocumentAsyncFilters)
                    {
                        hash.Add(filter.GetType());
                    }
                }
            }

            return hash.ToHashCode();
        }

        private bool TryGetValidEntry(
            DocumentCacheKey key,
            IEdmModel model,
            int optionsFingerprint,
            out OpenApiDocument document)
        {
            if (this.documentEntries.TryGetValue(key, out var entry)
                && ReferenceEquals(entry.Model, model)
                && entry.OptionsFingerprint == optionsFingerprint
                && (entry.ChangeToken == null || !entry.ChangeToken.HasChanged))
            {
                document = entry.Document;
                return true;
            }

            document = null!;
            return false;
        }

        internal readonly record struct DocumentCacheKey(
            string DocumentName,
            string NormalizedHost,
            string NormalizedBasePath,
            string NormalizedRoutePrefix);

        private sealed record CachedDocumentEntry(
            OpenApiDocument Document,
            IEdmModel Model,
            IChangeToken? ChangeToken,
            int OptionsFingerprint);

        private sealed record CachedPathProviderEntry(
            IEdmModel Model,
            EndpointDataSource EndpointDataSource,
            ODataEndpointPathProvider Provider);
    }
}

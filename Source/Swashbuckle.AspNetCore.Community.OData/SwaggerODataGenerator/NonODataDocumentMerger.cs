// -----------------------------------------------------------------------------
// <copyright file="NonODataDocumentMerger.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator
{
    /// <summary>
    /// Generates an OpenAPI document for non-OData ASP.NET Core endpoints via Swashbuckle's
    /// <see cref="SwaggerGenerator"/> and merges it into a generated OData OpenAPI document.
    /// </summary>
    internal static class NonODataDocumentMerger
    {
        internal static void Merge(
            OpenApiDocument targetDocument,
            string documentName,
            OpenApiInfo? info,
            SwaggerGeneratorOptions? swaggerGenOptions,
            IServiceProvider serviceProvider,
            string? host,
            string? basePath)
        {
            var generator = TryCreateNonODataGenerator(documentName, info, swaggerGenOptions, serviceProvider);
            if (generator == null)
            {
                return;
            }

            var nonODataDocument = generator.GetSwagger(documentName, host, basePath);
            MergeDocuments(targetDocument, nonODataDocument);
        }

        internal static async Task MergeAsync(
            OpenApiDocument targetDocument,
            string documentName,
            OpenApiInfo? info,
            SwaggerGeneratorOptions? swaggerGenOptions,
            IServiceProvider serviceProvider,
            string? host,
            string? basePath)
        {
            var generator = TryCreateNonODataGenerator(documentName, info, swaggerGenOptions, serviceProvider);
            if (generator == null)
            {
                return;
            }

            var nonODataDocument = await generator.GetSwaggerAsync(documentName, host, basePath).ConfigureAwait(false);
            MergeDocuments(targetDocument, nonODataDocument);
        }

        private static SwaggerGenerator? TryCreateNonODataGenerator(
            string documentName,
            OpenApiInfo? info,
            SwaggerGeneratorOptions? swaggerGenOptions,
            IServiceProvider serviceProvider)
        {
            var apiDescriptionsProvider = serviceProvider.GetService<IApiDescriptionGroupCollectionProvider>();
            var schemaGenerator = serviceProvider.GetService<ISchemaGenerator>();
            if (apiDescriptionsProvider == null || schemaGenerator == null)
            {
                return null;
            }

            var filteredProvider = new NonODataApiDescriptionGroupCollectionProvider(apiDescriptionsProvider);
            if (!filteredProvider.HasNonODataDescriptions)
            {
                return null;
            }

            var clonedOptions = CloneGeneratorOptionsForNonODataMerge(swaggerGenOptions, documentName, info);
            var authSchemeProvider = serviceProvider.GetService<IAuthenticationSchemeProvider>();
            return authSchemeProvider != null
                ? new SwaggerGenerator(clonedOptions, filteredProvider, schemaGenerator, authSchemeProvider)
                : new SwaggerGenerator(clonedOptions, filteredProvider, schemaGenerator);
        }

        private static SwaggerGeneratorOptions CloneGeneratorOptionsForNonODataMerge(
            SwaggerGeneratorOptions? source,
            string documentName,
            OpenApiInfo? info)
        {
            var cloned = new SwaggerGeneratorOptions();

            if (source != null)
            {
                cloned.SwaggerDocs = new Dictionary<string, OpenApiInfo>(source.SwaggerDocs);
                cloned.DocInclusionPredicate = source.DocInclusionPredicate;
                cloned.IgnoreObsoleteActions = source.IgnoreObsoleteActions;
                cloned.ConflictingActionsResolver = source.ConflictingActionsResolver;
                cloned.OperationIdSelector = source.OperationIdSelector;
                cloned.TagsSelector = source.TagsSelector;
                cloned.SortKeySelector = source.SortKeySelector;
                cloned.PathGroupSelector = source.PathGroupSelector;
                cloned.InferSecuritySchemes = source.InferSecuritySchemes;
                cloned.SecuritySchemesSelector = source.SecuritySchemesSelector;
                cloned.DescribeAllParametersInCamelCase = source.DescribeAllParametersInCamelCase;
                cloned.SchemaComparer = source.SchemaComparer;
                cloned.XmlCommentEndOfLine = source.XmlCommentEndOfLine;

                foreach (var server in source.Servers)
                {
                    cloned.Servers.Add(server);
                }

                foreach (var scheme in source.SecuritySchemes)
                {
                    cloned.SecuritySchemes[scheme.Key] = scheme.Value;
                }

                foreach (var requirement in source.SecurityRequirements)
                {
                    cloned.SecurityRequirements.Add(requirement);
                }

                foreach (var filter in source.ParameterFilters)
                {
                    cloned.ParameterFilters.Add(filter);
                }

                foreach (var filter in source.ParameterAsyncFilters)
                {
                    cloned.ParameterAsyncFilters.Add(filter);
                }

                foreach (var filter in source.RequestBodyFilters)
                {
                    cloned.RequestBodyFilters.Add(filter);
                }

                foreach (var filter in source.RequestBodyAsyncFilters)
                {
                    cloned.RequestBodyAsyncFilters.Add(filter);
                }

                foreach (var filter in source.OperationFilters)
                {
                    cloned.OperationFilters.Add(filter);
                }

                foreach (var filter in source.OperationAsyncFilters)
                {
                    cloned.OperationAsyncFilters.Add(filter);
                }
            }

            if (!cloned.SwaggerDocs.ContainsKey(documentName))
            {
                cloned.SwaggerDocs[documentName] = info != null ? new OpenApiInfo(info) : new OpenApiInfo();
            }

            return cloned;
        }

        private static void MergeDocuments(OpenApiDocument target, OpenApiDocument source)
        {
            MergeComponents(target, source.Components);
            MergeSecurity(target, source.Security);
            MergeTags(target, source.Tags);
            MergePaths(target, source.Paths);

            target.RegisterComponents();
            target.SetReferenceHostDocument();
        }

        private static void MergeComponents(OpenApiDocument target, OpenApiComponents? sourceComponents)
        {
            if (sourceComponents == null)
            {
                return;
            }

            target.Components ??= new OpenApiComponents();

            MergeDictionary(sourceComponents.Schemas, () => target.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Parameters, () => target.Components.Parameters ??= new Dictionary<string, IOpenApiParameter>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Responses, () => target.Components.Responses ??= new Dictionary<string, IOpenApiResponse>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.RequestBodies, () => target.Components.RequestBodies ??= new Dictionary<string, IOpenApiRequestBody>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Headers, () => target.Components.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Examples, () => target.Components.Examples ??= new Dictionary<string, IOpenApiExample>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Links, () => target.Components.Links ??= new Dictionary<string, IOpenApiLink>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.Callbacks, () => target.Components.Callbacks ??= new Dictionary<string, IOpenApiCallback>(StringComparer.Ordinal));
            MergeDictionary(sourceComponents.SecuritySchemes, () => target.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal));
        }

        private static void MergeDictionary<TValue>(
            IDictionary<string, TValue>? source,
            Func<IDictionary<string, TValue>> getTarget)
        {
            if (source == null || source.Count == 0)
            {
                return;
            }

            var target = getTarget();
            foreach (var entry in source)
            {
                if (!target.ContainsKey(entry.Key))
                {
                    target[entry.Key] = entry.Value;
                }
            }
        }

        private static void MergeSecurity(OpenApiDocument target, IList<OpenApiSecurityRequirement>? sourceSecurity)
        {
            if (sourceSecurity == null || sourceSecurity.Count == 0)
            {
                return;
            }

            target.Security ??= [];
            var existingSignatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var existing in target.Security)
            {
                existingSignatures.Add(BuildSecurityRequirementSignature(existing));
            }

            foreach (var requirement in sourceSecurity)
            {
                if (existingSignatures.Add(BuildSecurityRequirementSignature(requirement)))
                {
                    target.Security.Add(requirement);
                }
            }
        }

        private static string BuildSecurityRequirementSignature(OpenApiSecurityRequirement requirement)
        {
            if (requirement.Count == 0)
            {
                return string.Empty;
            }

            var keys = new List<string>(requirement.Count);
            foreach (var key in requirement.Keys)
            {
                keys.Add(key.Reference?.Id ?? string.Empty);
            }

            keys.Sort(StringComparer.Ordinal);
            return string.Join('\0', keys);
        }

        private static void MergeTags(OpenApiDocument target, ISet<OpenApiTag>? sourceTags)
        {
            if (sourceTags == null || sourceTags.Count == 0)
            {
                return;
            }

            target.Tags ??= new HashSet<OpenApiTag>();
            var existingNames = new HashSet<string>(
                target.Tags.Where(t => !string.IsNullOrEmpty(t.Name)).Select(t => t.Name ?? string.Empty),
                StringComparer.Ordinal);

            foreach (var tag in sourceTags)
            {
                if (!string.IsNullOrEmpty(tag.Name) && existingNames.Add(tag.Name))
                {
                    target.Tags.Add(tag);
                }
            }
        }

        private static void MergePaths(OpenApiDocument target, OpenApiPaths? sourcePaths)
        {
            if (sourcePaths == null || sourcePaths.Count == 0)
            {
                return;
            }

            target.Paths ??= [];
            var usedOperationIds = CollectOperationIds(target.Paths);

            foreach (var entry in sourcePaths)
            {
                if (entry.Value == null || target.Paths.ContainsKey(entry.Key))
                {
                    continue;
                }

                if (entry.Value.Operations != null)
                {
                    foreach (var operation in entry.Value.Operations.Values)
                    {
                        if (!string.IsNullOrEmpty(operation?.OperationId))
                        {
                            operation.OperationId = AllocateUniqueOperationId(usedOperationIds, operation.OperationId);
                        }
                    }
                }

                target.Paths.Add(entry.Key, entry.Value);
            }
        }

        private static HashSet<string> CollectOperationIds(OpenApiPaths paths)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pathItem in paths.Values)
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

        private sealed class NonODataApiDescriptionGroupCollectionProvider : IApiDescriptionGroupCollectionProvider
        {
            public NonODataApiDescriptionGroupCollectionProvider(IApiDescriptionGroupCollectionProvider inner)
            {
                var groups = inner.ApiDescriptionGroups.Items;
                var filteredGroups = new List<ApiDescriptionGroup>(groups.Count);
                var hasAny = false;

                foreach (var group in groups)
                {
                    List<ApiDescription>? nonODataItems = null;
                    foreach (var item in group.Items)
                    {
                        if (!IsODataEndpoint(item))
                        {
                            nonODataItems ??= new List<ApiDescription>(group.Items.Count);
                            nonODataItems.Add(item);
                        }
                    }

                    if (nonODataItems != null)
                    {
                        hasAny = true;
                        filteredGroups.Add(new ApiDescriptionGroup(group.GroupName, nonODataItems));
                    }
                }

                this.HasNonODataDescriptions = hasAny;
                this.ApiDescriptionGroups = new ApiDescriptionGroupCollection(filteredGroups, inner.ApiDescriptionGroups.Version);
            }

            public bool HasNonODataDescriptions { get; }

            public ApiDescriptionGroupCollection ApiDescriptionGroups { get; }

            private static bool IsODataEndpoint(ApiDescription description)
            {
                var metadata = description.ActionDescriptor?.EndpointMetadata;
                if (metadata == null)
                {
                    return false;
                }

                for (var i = 0; i < metadata.Count; i++)
                {
                    if (metadata[i] is IODataRoutingMetadata)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}

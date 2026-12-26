// -----------------------------------------------------------------------------
// <copyright file="ODataQueryOptionsApplier.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;

namespace Swashbuckle.AspNetCore.Community.OData.OpenApi
{
    /// <summary>
    /// Applies OData query parameters and pagination notes consistently across
    /// both <see cref="ODataQueryOptionsDocumentFilter"/> and the enhanced generator.
    /// </summary>
    internal static class ODataQueryOptionsApplier
    {
        internal const string PaginationAnnotationNote = "Response includes OData annotations: @odata.count, @odata.nextLink";

        internal static void Apply(OpenApiDocument? document, ODataQueryOptionsSettings settings, IEdmModel? model = null)
        {
            if (document?.Paths == null || document.Paths.Count == 0)
            {
                return;
            }

            var singletonLookup = BuildSingletonLookup(model);
            var queryParameters = BuildQueryParameters(settings);

            foreach (var path in document.Paths)
            {
                if (path.Value?.Operations is not { } operations)
                {
                    continue;
                }

                if (!operations.TryGetValue(HttpMethod.Get, out var getOperation) || getOperation == null)
                {
                    continue;
                }

                if (!IsCollectionEndpoint(path.Key, singletonLookup, document, getOperation))
                {
                    continue;
                }

                AddParametersToOperation(getOperation, queryParameters);

                if (settings.EnablePagination
                    && getOperation.Responses is { } responses
                    && responses.TryGetValue("200", out var response)
                    && response != null)
                {
                    AddPaginationNote(response);
                }
            }
        }

        internal static bool IsCollectionEndpoint(
            string? path,
            IReadOnlyDictionary<string, IEdmSingleton>? singletons = null,
            OpenApiDocument? document = null,
            OpenApiOperation? getOperation = null)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var trimmed = path.Trim();
            if (trimmed == "/")
            {
                return false;
            }

            var segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return false;
            }

            var lastSegment = segments[^1];
            if ((lastSegment.StartsWith('{') && lastSegment.EndsWith('}'))
                || string.Equals(lastSegment, "$metadata", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lastSegment, "$count", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lastSegment, "$value", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lastSegment, "$ref", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Keyed paths, key-as-segment paths, and parameterized function paths are collections
            // only when the 200 response explicitly describes a collection (e.g., collection navs or composable collection functions).
            var hasKeyOrTemplate = trimmed.Contains('(')
                || trimmed.Contains(')')
                || trimmed.Contains('{')
                || trimmed.Contains('}');
            if (hasKeyOrTemplate)
            {
                return document != null
                    && getOperation != null
                    && IsExplicitCollectionResponse(document, getOperation);
            }

            if (singletons != null && singletons.TryGetValue(segments[0], out var singleton))
            {
                if (segments.Length == 1)
                {
                    return false;
                }

                var property = singleton.EntityType.FindProperty(segments[1]);
                if (property != null && !property.Type.IsCollection())
                {
                    return false;
                }
            }

            if (singletons == null && document != null && getOperation != null && IsSingleEntityResponse(document, getOperation))
            {
                return false;
            }

            return true;
        }

        private static bool IsExplicitCollectionResponse(OpenApiDocument document, OpenApiOperation operation)
        {
            if (operation.Responses == null
                || !operation.Responses.TryGetValue("200", out var response)
                || response == null)
            {
                return false;
            }

            if (response is OpenApiResponseReference responseRef)
            {
                var refId = responseRef.Reference?.Id;
                if (!string.IsNullOrEmpty(refId)
                    && refId.Contains("CollectionResponse", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(refId)
                    && document.Components?.Responses != null
                    && document.Components.Responses.TryGetValue(refId, out var targetResponse))
                {
                    response = targetResponse;
                }
            }

            if (response.Content == null || response.Content.Count == 0)
            {
                return false;
            }

            foreach (var content in response.Content.Values)
            {
                var schema = content.Schema;
                if (schema == null)
                {
                    continue;
                }

                if (schema is OpenApiSchemaReference schemaRef)
                {
                    var refId = schemaRef.Reference?.Id;
                    if (!string.IsNullOrEmpty(refId)
                        && refId.Contains("CollectionResponse", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (!string.IsNullOrEmpty(refId)
                        && document.Components?.Schemas != null
                        && document.Components.Schemas.TryGetValue(refId, out var resolved))
                    {
                        schema = resolved;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (IsCollectionSchema(schema))
                {
                    return true;
                }
            }

            return false;
        }

        internal static (int MaxTop, int DefaultTop) NormalizeTopBounds(int maxTop, int defaultTop)
        {
            var clampedMaxTop = Math.Max(0, maxTop);
            var clampedDefaultTop = clampedMaxTop > 0
                ? Math.Clamp(defaultTop, 0, clampedMaxTop)
                : Math.Max(0, defaultTop);

            return (clampedMaxTop, clampedDefaultTop);
        }

        private static bool IsSingleEntityResponse(OpenApiDocument document, OpenApiOperation operation)
        {
            if (operation.Responses == null
                || !operation.Responses.TryGetValue("200", out var response)
                || response == null)
            {
                return false;
            }

            if (response is OpenApiResponseReference responseRef)
            {
                var refId = responseRef.Reference?.Id;
                if (!string.IsNullOrEmpty(refId)
                    && refId.Contains("CollectionResponse", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (!string.IsNullOrEmpty(refId)
                    && document.Components?.Responses != null
                    && document.Components.Responses.TryGetValue(refId, out var targetResponse))
                {
                    response = targetResponse;
                }
            }

            if (response.Content == null || response.Content.Count == 0)
            {
                return false;
            }

            foreach (var content in response.Content.Values)
            {
                var schema = content.Schema;
                if (schema == null)
                {
                    continue;
                }

                if (schema is OpenApiSchemaReference schemaRef)
                {
                    var refId = schemaRef.Reference?.Id;
                    if (!string.IsNullOrEmpty(refId)
                        && refId.Contains("CollectionResponse", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    if (!string.IsNullOrEmpty(refId)
                        && document.Components?.Schemas != null
                        && document.Components.Schemas.TryGetValue(refId, out var resolved))
                    {
                        schema = resolved;
                    }
                    else
                    {
                        // Referenced entity schema without CollectionResponse naming indicates a single-entity / singleton response.
                        return true;
                    }
                }

                if (IsCollectionSchema(schema))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsCollectionSchema(IOpenApiSchema schema)
        {
            if (schema.Items != null || (schema.Type & JsonSchemaType.Array) != 0)
            {
                return true;
            }

            if (schema.Properties != null
                && schema.Properties.TryGetValue("value", out var valueProp)
                && valueProp != null
                && (valueProp.Items != null || (valueProp.Type & JsonSchemaType.Array) != 0))
            {
                return true;
            }

            if (schema.AllOf != null)
            {
                foreach (var sub in schema.AllOf)
                {
                    if (IsCollectionSchema(sub))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Dictionary<string, IEdmSingleton>? BuildSingletonLookup(IEdmModel? model)
        {
            var singletons = model?.EntityContainer?.Singletons();
            if (singletons == null)
            {
                return null;
            }

            var lookup = new Dictionary<string, IEdmSingleton>(StringComparer.OrdinalIgnoreCase);
            foreach (var singleton in singletons)
            {
                lookup[singleton.Name] = singleton;
            }

            return lookup.Count > 0 ? lookup : null;
        }

        private static List<OpenApiParameter> BuildQueryParameters(ODataQueryOptionsSettings settings)
        {
            var parameters = new List<OpenApiParameter>(9);

            if (settings.EnableFilter)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$filter",
                    In = ParameterLocation.Query,
                    Description = "Filter the results using OData filter expressions. " +
                        "Examples: Name eq 'John', Age gt 18, contains(Name, 'Smith')",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    Example = settings.FilterExample != null ? JsonValue.Create(settings.FilterExample) : null
                });
            }

            if (settings.EnableSelect)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$select",
                    In = ParameterLocation.Query,
                    Description = "Select specific properties to include in the response. " +
                        "Example: $select=Name,Age,Email",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    Example = settings.SelectExample != null ? JsonValue.Create(settings.SelectExample) : null
                });
            }

            if (settings.EnableExpand)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$expand",
                    In = ParameterLocation.Query,
                    Description = "Expand related entities. " +
                        "Examples: $expand=Orders, $expand=Orders($filter=Amount gt 100)",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    Example = settings.ExpandExample != null ? JsonValue.Create(settings.ExpandExample) : null
                });
            }

            if (settings.EnableOrderBy)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$orderby",
                    In = ParameterLocation.Query,
                    Description = "Order results by properties. " +
                        "Examples: $orderby=Name, $orderby=Age desc, $orderby=Name asc,Age desc",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    Example = settings.OrderByExample != null ? JsonValue.Create(settings.OrderByExample) : null
                });
            }

            if (settings.EnableTop)
            {
                var (clampedMaxTop, clampedDefaultTop) = NormalizeTopBounds(settings.MaxTop, settings.DefaultTop);
                var topSchema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Format = "int32",
                    Minimum = "0",
                    Default = JsonValue.Create(clampedDefaultTop)
                };

                if (clampedMaxTop > 0)
                {
                    topSchema.Maximum = clampedMaxTop.ToString(CultureInfo.InvariantCulture);
                }

                var topDescription = clampedMaxTop > 0
                    ? $"Limit the number of results. Maximum: {clampedMaxTop}"
                    : "Limit the number of results.";

                parameters.Add(new OpenApiParameter
                {
                    Name = "$top",
                    In = ParameterLocation.Query,
                    Description = topDescription,
                    Required = false,
                    Schema = topSchema,
                    Example = JsonValue.Create(clampedDefaultTop)
                });
            }

            if (settings.EnableSkip)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$skip",
                    In = ParameterLocation.Query,
                    Description = "Skip the first N results (for pagination).",
                    Required = false,
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Integer,
                        Format = "int32",
                        Minimum = "0",
                        Default = JsonValue.Create(0)
                    },
                    Example = JsonValue.Create(0)
                });
            }

            if (settings.EnableCount)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$count",
                    In = ParameterLocation.Query,
                    Description = "Include total count of results in response. " +
                        "Set to true to include @odata.count in response.",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean },
                    Example = JsonValue.Create(false)
                });
            }

            if (settings.EnableSearch)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$search",
                    In = ParameterLocation.Query,
                    Description = "Free-text search across entity properties. " +
                        "Example: $search=blue shirt",
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                });
            }

            if (settings.EnableFormat)
            {
                parameters.Add(new OpenApiParameter
                {
                    Name = "$format",
                    In = ParameterLocation.Query,
                    Description = "Specify response format. " +
                        "Examples: application/json, application/json;odata.metadata=minimal",
                    Required = false,
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum =
                        [
                            JsonValue.Create("application/json"),
                            JsonValue.Create("application/json;odata.metadata=none"),
                            JsonValue.Create("application/json;odata.metadata=minimal"),
                            JsonValue.Create("application/json;odata.metadata=full")
                        ]
                    }
                });
            }

            return parameters;
        }

        private static void AddParametersToOperation(OpenApiOperation operation, List<OpenApiParameter> queryParameters)
        {
            if (queryParameters.Count == 0)
            {
                return;
            }

            var operationParameters = operation.Parameters ??= [];
            HashSet<string>? existingNames = null;

            if (operationParameters.Count > 0)
            {
                existingNames = new HashSet<string>(operationParameters.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var existing in operationParameters)
                {
                    if (existing.Name != null)
                    {
                        existingNames.Add(existing.Name);
                    }
                }
            }

            foreach (var parameter in queryParameters)
            {
                if (existingNames == null || (parameter.Name != null && !existingNames.Contains(parameter.Name)))
                {
                    operationParameters.Add(parameter);
                }
            }
        }

        private static void AddPaginationNote(IOpenApiResponse response)
        {
            if (response.Content == null || response.Content.Count == 0)
            {
                return;
            }

            var hasCollectionSchema = false;

            foreach (var content in response.Content.Values)
            {
                if (content.Schema is OpenApiSchema inlineSchema)
                {
                    if (inlineSchema.Items != null)
                    {
                        inlineSchema.Description ??= PaginationAnnotationNote;
                        hasCollectionSchema = true;
                    }
                    else if (inlineSchema.Properties != null && inlineSchema.Properties.ContainsKey("value"))
                    {
                        hasCollectionSchema = true;
                    }
                }
                else if (content.Schema is OpenApiSchemaReference)
                {
                    // Never mutate shared component schemas; annotate the response description instead.
                    hasCollectionSchema = true;
                }
            }

            if (!hasCollectionSchema)
            {
                return;
            }

            if (response is OpenApiResponse mutableResponse)
            {
                mutableResponse.Description = AppendPaginationNote(mutableResponse.Description);
            }
            else if (response is OpenApiResponseReference responseReference)
            {
                // Setting Description on OpenApiResponseReference overrides the local reference only, leaving Components.Responses untouched.
                responseReference.Description = AppendPaginationNote(responseReference.Description);
            }
        }

        private static string AppendPaginationNote(string? existingDescription)
        {
            if (string.IsNullOrWhiteSpace(existingDescription))
            {
                return PaginationAnnotationNote;
            }

            return existingDescription.Contains("@odata.count", StringComparison.OrdinalIgnoreCase)
                ? existingDescription
                : $"{existingDescription} ({PaginationAnnotationNote})";
        }
    }
}

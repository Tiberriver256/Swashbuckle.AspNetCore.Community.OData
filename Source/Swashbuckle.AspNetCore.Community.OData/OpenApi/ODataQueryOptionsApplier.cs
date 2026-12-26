// -----------------------------------------------------------------------------
// <copyright file="ODataQueryOptionsApplier.cs" company=".NET Foundation">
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
using Microsoft.AspNetCore.OData.Query;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;

namespace Swashbuckle.AspNetCore.Community.OData.OpenApi
{
    /// <summary>
    /// Per-endpoint OData query constraints discovered from <see cref="EnableQueryAttribute"/>.
    /// </summary>
    internal sealed record ODataQueryEndpointPolicy(
        AllowedQueryOptions? AllowedQueryOptions,
        int? MaxTop,
        int? PageSize);

    /// <summary>
    /// Applies OData query parameters and pagination notes consistently across
    /// both <see cref="ODataQueryOptionsDocumentFilter"/> and the enhanced generator.
    /// </summary>
    internal static class ODataQueryOptionsApplier
    {
        internal const string PaginationAnnotationNote = "Response includes OData annotations: @odata.count, @odata.nextLink";

        private const string ComponentFilterKey = "odata-filter";
        private const string ComponentSelectKey = "odata-select";
        private const string ComponentExpandKey = "odata-expand";
        private const string ComponentOrderByKey = "odata-orderby";
        private const string ComponentTopKey = "odata-top";
        private const string ComponentSkipKey = "odata-skip";
        private const string ComponentCountKey = "odata-count";
        private const string ComponentSearchKey = "odata-search";
        private const string ComponentFormatKey = "odata-format";

        private static readonly HashSet<string> ManagedQueryParameterNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "$filter",
            "$select",
            "$expand",
            "$orderby",
            "$top",
            "$skip",
            "$count",
            "$search",
            "$format"
        };

        internal static void Apply(
            OpenApiDocument? document,
            ODataQueryOptionsSettings settings,
            IEdmModel? model = null,
            IReadOnlyDictionary<string, ODataQueryEndpointPolicy>? endpointPolicies = null,
            int? globalMaxTop = null,
            bool useComponentParameters = false,
            bool reconcileExistingParameters = false)
        {
            if (document?.Paths == null || document.Paths.Count == 0)
            {
                return;
            }

            var singletonLookup = BuildSingletonLookup(model);
            var baseMaxTop = ComputeEffectiveMaxTop(settings.MaxTop, globalMaxTop, endpointMaxTop: null);
            var registeredAnyComponentParameter = false;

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

                ODataQueryEndpointPolicy? policy = null;
                endpointPolicies?.TryGetValue(path.Key, out policy);

                var targetEntityType = settings.DeriveExamplesFromEdm && model != null
                    ? ResolveCollectionEntityType(path.Key, model)
                    : null;

                var operationParams = BuildOperationQueryParameters(
                    document,
                    settings,
                    targetEntityType,
                    policy,
                    baseMaxTop,
                    globalMaxTop,
                    useComponentParameters,
                    ref registeredAnyComponentParameter);

                AddParametersToOperation(getOperation, operationParams, reconcileExistingParameters);

                if (settings.EnablePagination
                    && getOperation.Responses is { } responses
                    && responses.TryGetValue("200", out var response)
                    && response != null)
                {
                    AddPaginationNote(response);
                }
            }

            if (registeredAnyComponentParameter)
            {
                document.RegisterComponents();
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

        internal static (int MaxTop, int DefaultTop) NormalizeTopBounds(int maxTop, int defaultTop)
        {
            var clampedMaxTop = Math.Max(0, maxTop);
            var clampedDefaultTop = clampedMaxTop > 0
                ? Math.Clamp(defaultTop, 0, clampedMaxTop)
                : Math.Max(0, defaultTop);

            return (clampedMaxTop, clampedDefaultTop);
        }

        internal static int ComputeEffectiveMaxTop(int settingsMaxTop, int? globalMaxTop, int? endpointMaxTop)
        {
            var effective = Math.Max(0, settingsMaxTop);

            if (globalMaxTop is > 0)
            {
                effective = effective > 0 ? Math.Min(effective, globalMaxTop.Value) : globalMaxTop.Value;
            }

            if (endpointMaxTop is > 0)
            {
                effective = effective > 0 ? Math.Min(effective, endpointMaxTop.Value) : endpointMaxTop.Value;
            }

            return effective;
        }

        internal static IEdmEntityType? ResolveCollectionEntityType(string path, IEdmModel model)
        {
            if (string.IsNullOrWhiteSpace(path) || model.EntityContainer == null)
            {
                return null;
            }

            var segments = path.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return null;
            }

            var firstSegmentName = StripSegmentParameters(segments[0]);
            var currentType = FindRootEntityType(model, firstSegmentName);
            if (currentType == null)
            {
                return null;
            }

            for (var i = 1; i < segments.Length; i++)
            {
                var segment = segments[i];
                if (segment.StartsWith('{') && segment.EndsWith('}'))
                {
                    continue;
                }

                var segmentName = StripSegmentParameters(segment);
                if (currentType.FindProperty(segmentName) is IEdmNavigationProperty navProperty)
                {
                    currentType = navProperty.ToEntityType();
                    continue;
                }

                if (model.FindDeclaredType(segmentName) is IEdmEntityType castEntityType)
                {
                    currentType = castEntityType;
                    continue;
                }

                var operationReturnType = TryResolveOperationReturnEntityType(model, segmentName);
                if (operationReturnType != null)
                {
                    currentType = operationReturnType;
                    continue;
                }

                return null;
            }

            return currentType;
        }

        private static IEdmEntityType? FindRootEntityType(IEdmModel model, string name)
        {
            var entitySet = model.EntityContainer.FindEntitySet(name)
                ?? model.EntityContainer.EntitySets()
                    .FirstOrDefault(es => string.Equals(es.Name, name, StringComparison.OrdinalIgnoreCase));
            if (entitySet != null)
            {
                return entitySet.EntityType;
            }

            var singleton = model.EntityContainer.FindSingleton(name)
                ?? model.EntityContainer.Singletons()
                    .FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            return singleton?.EntityType;
        }

        private static IEdmEntityType? TryResolveOperationReturnEntityType(IEdmModel model, string operationName)
        {
            foreach (var operation in model.FindDeclaredOperations(operationName))
            {
                var returnType = operation.GetReturn()?.Type;
                if (returnType == null)
                {
                    continue;
                }

                if (returnType.IsCollection()
                    && returnType.AsCollection().ElementType().Definition is IEdmEntityType elementEntityType)
                {
                    return elementEntityType;
                }
            }

            return null;
        }

        private static string StripSegmentParameters(string segment)
        {
            var parenIndex = segment.IndexOf('(');
            return parenIndex >= 0 ? segment[..parenIndex] : segment;
        }

        private static List<(string Name, IOpenApiParameter Parameter)> BuildOperationQueryParameters(
            OpenApiDocument document,
            ODataQueryOptionsSettings settings,
            IEdmEntityType? entityType,
            ODataQueryEndpointPolicy? policy,
            int baseMaxTop,
            int? globalMaxTop,
            bool useComponentParameters,
            ref bool registeredAnyComponentParameter)
        {
            var allowed = policy?.AllowedQueryOptions;
            var parameters = new List<(string Name, IOpenApiParameter Parameter)>(9);

            if (IsQueryOptionEnabled(settings.EnableFilter, allowed, AllowedQueryOptions.Filter))
            {
                var derivedFilter = string.IsNullOrWhiteSpace(settings.FilterExample) && entityType != null
                    ? DeriveFilterExample(entityType)
                    : null;
                var hasCustomOverride = derivedFilter != null;

                IOpenApiParameter param = useComponentParameters && !hasCustomOverride
                    ? GetOrCreateComponentParameter(
                        document,
                        ComponentFilterKey,
                        () => CreateFilterParameter(settings.FilterExample, derivedExample: null),
                        ref registeredAnyComponentParameter)
                    : CreateFilterParameter(settings.FilterExample, derivedFilter);

                parameters.Add(("$filter", param));
            }

            if (IsQueryOptionEnabled(settings.EnableSelect, allowed, AllowedQueryOptions.Select))
            {
                var derivedSelect = string.IsNullOrWhiteSpace(settings.SelectExample) && entityType != null
                    ? DeriveSelectExample(entityType)
                    : null;
                var hasCustomOverride = derivedSelect != null;

                IOpenApiParameter param = useComponentParameters && !hasCustomOverride
                    ? GetOrCreateComponentParameter(
                        document,
                        ComponentSelectKey,
                        () => CreateSelectParameter(settings.SelectExample, derivedExample: null),
                        ref registeredAnyComponentParameter)
                    : CreateSelectParameter(settings.SelectExample, derivedSelect);

                parameters.Add(("$select", param));
            }

            if (IsQueryOptionEnabled(settings.EnableExpand, allowed, AllowedQueryOptions.Expand))
            {
                var derivedExpand = string.IsNullOrWhiteSpace(settings.ExpandExample) && entityType != null
                    ? DeriveExpandExample(entityType)
                    : null;
                var hasCustomOverride = derivedExpand != null;

                IOpenApiParameter param = useComponentParameters && !hasCustomOverride
                    ? GetOrCreateComponentParameter(
                        document,
                        ComponentExpandKey,
                        () => CreateExpandParameter(settings.ExpandExample, derivedExample: null),
                        ref registeredAnyComponentParameter)
                    : CreateExpandParameter(settings.ExpandExample, derivedExpand);

                parameters.Add(("$expand", param));
            }

            if (IsQueryOptionEnabled(settings.EnableOrderBy, allowed, AllowedQueryOptions.OrderBy))
            {
                var derivedOrderBy = string.IsNullOrWhiteSpace(settings.OrderByExample) && entityType != null
                    ? DeriveOrderByExample(entityType)
                    : null;
                var hasCustomOverride = derivedOrderBy != null;

                IOpenApiParameter param = useComponentParameters && !hasCustomOverride
                    ? GetOrCreateComponentParameter(
                        document,
                        ComponentOrderByKey,
                        () => CreateOrderByParameter(settings.OrderByExample, derivedExample: null),
                        ref registeredAnyComponentParameter)
                    : CreateOrderByParameter(settings.OrderByExample, derivedOrderBy);

                parameters.Add(("$orderby", param));
            }

            if (IsQueryOptionEnabled(settings.EnableTop, allowed, AllowedQueryOptions.Top))
            {
                var effectiveMaxTop = ComputeEffectiveMaxTop(settings.MaxTop, globalMaxTop, policy?.MaxTop);
                var pageSize = policy?.PageSize is > 0 && (effectiveMaxTop == 0 || effectiveMaxTop >= policy.PageSize.Value)
                    ? policy.PageSize
                    : null;
                var hasCustomOverride = effectiveMaxTop != baseMaxTop || pageSize.HasValue;

                IOpenApiParameter param = useComponentParameters && !hasCustomOverride
                    ? GetOrCreateComponentParameter(
                        document,
                        ComponentTopKey,
                        () => CreateTopParameter(baseMaxTop, pageSize: null),
                        ref registeredAnyComponentParameter)
                    : CreateTopParameter(effectiveMaxTop, pageSize);

                parameters.Add(("$top", param));
            }

            if (IsQueryOptionEnabled(settings.EnableSkip, allowed, AllowedQueryOptions.Skip))
            {
                IOpenApiParameter param = useComponentParameters
                    ? GetOrCreateComponentParameter(document, ComponentSkipKey, CreateSkipParameter, ref registeredAnyComponentParameter)
                    : CreateSkipParameter();

                parameters.Add(("$skip", param));
            }

            if (IsQueryOptionEnabled(settings.EnableCount, allowed, AllowedQueryOptions.Count))
            {
                IOpenApiParameter param = useComponentParameters
                    ? GetOrCreateComponentParameter(document, ComponentCountKey, CreateCountParameter, ref registeredAnyComponentParameter)
                    : CreateCountParameter();

                parameters.Add(("$count", param));
            }

            if (IsQueryOptionEnabled(settings.EnableSearch, allowed, AllowedQueryOptions.Search))
            {
                IOpenApiParameter param = useComponentParameters
                    ? GetOrCreateComponentParameter(document, ComponentSearchKey, CreateSearchParameter, ref registeredAnyComponentParameter)
                    : CreateSearchParameter();

                parameters.Add(("$search", param));
            }

            if (IsQueryOptionEnabled(settings.EnableFormat, allowed, AllowedQueryOptions.Format))
            {
                IOpenApiParameter param = useComponentParameters
                    ? GetOrCreateComponentParameter(document, ComponentFormatKey, CreateFormatParameter, ref registeredAnyComponentParameter)
                    : CreateFormatParameter();

                parameters.Add(("$format", param));
            }

            return parameters;
        }

        private static bool IsQueryOptionEnabled(
            bool settingEnabled,
            AllowedQueryOptions? allowedOptions,
            AllowedQueryOptions optionFlag) =>
            settingEnabled && (!allowedOptions.HasValue || (allowedOptions.Value & optionFlag) != 0);

        private static OpenApiParameterReference GetOrCreateComponentParameter(
            OpenApiDocument document,
            string componentKey,
            Func<OpenApiParameter> factory,
            ref bool registeredAnyComponentParameter)
        {
            document.Components ??= new OpenApiComponents();
            document.Components.Parameters ??= new Dictionary<string, IOpenApiParameter>(StringComparer.Ordinal);

            if (!document.Components.Parameters.ContainsKey(componentKey))
            {
                document.Components.Parameters[componentKey] = factory();
                registeredAnyComponentParameter = true;
            }

            return new OpenApiParameterReference(componentKey, document);
        }

        private static OpenApiParameter CreateFilterParameter(string? explicitExample, string? derivedExample)
        {
            var description = !string.IsNullOrWhiteSpace(derivedExample)
                ? $"Filter the results using OData filter expressions. Example: $filter={derivedExample}"
                : "Filter the results using OData filter expressions.";

            return new OpenApiParameter
            {
                Name = "$filter",
                In = ParameterLocation.Query,
                Description = description,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Example = !string.IsNullOrWhiteSpace(explicitExample) ? JsonValue.Create(explicitExample) : null
            };
        }

        private static OpenApiParameter CreateSelectParameter(string? explicitExample, string? derivedExample)
        {
            var description = !string.IsNullOrWhiteSpace(derivedExample)
                ? $"Select specific properties to include in the response. Example: $select={derivedExample}"
                : "Select specific properties to include in the response.";

            return new OpenApiParameter
            {
                Name = "$select",
                In = ParameterLocation.Query,
                Description = description,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Example = !string.IsNullOrWhiteSpace(explicitExample) ? JsonValue.Create(explicitExample) : null
            };
        }

        private static OpenApiParameter CreateExpandParameter(string? explicitExample, string? derivedExample)
        {
            var description = !string.IsNullOrWhiteSpace(derivedExample)
                ? $"Expand related entities. Example: $expand={derivedExample}"
                : "Expand related entities.";

            return new OpenApiParameter
            {
                Name = "$expand",
                In = ParameterLocation.Query,
                Description = description,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Example = !string.IsNullOrWhiteSpace(explicitExample) ? JsonValue.Create(explicitExample) : null
            };
        }

        private static OpenApiParameter CreateOrderByParameter(string? explicitExample, string? derivedExample)
        {
            var description = !string.IsNullOrWhiteSpace(derivedExample)
                ? $"Order results by properties. Example: $orderby={derivedExample}"
                : "Order results by properties.";

            return new OpenApiParameter
            {
                Name = "$orderby",
                In = ParameterLocation.Query,
                Description = description,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Example = !string.IsNullOrWhiteSpace(explicitExample) ? JsonValue.Create(explicitExample) : null
            };
        }

        private static OpenApiParameter CreateTopParameter(int maxTop, int? pageSize)
        {
            var topSchema = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Format = "int32",
                Minimum = "0"
            };

            if (maxTop > 0)
            {
                topSchema.Maximum = maxTop.ToString(CultureInfo.InvariantCulture);
            }

            var description = maxTop > 0
                ? $"Limit the number of results. Maximum: {maxTop}."
                : "Limit the number of results.";

            if (pageSize is > 0)
            {
                description = $"{description} Server page size: {pageSize.Value}.";
            }

            return new OpenApiParameter
            {
                Name = "$top",
                In = ParameterLocation.Query,
                Description = description,
                Required = false,
                Schema = topSchema
            };
        }

        private static OpenApiParameter CreateSkipParameter() => new()
        {
            Name = "$skip",
            In = ParameterLocation.Query,
            Description = "Skip the first N results (for pagination).",
            Required = false,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Format = "int32",
                Minimum = "0"
            }
        };

        private static OpenApiParameter CreateCountParameter() => new()
        {
            Name = "$count",
            In = ParameterLocation.Query,
            Description = "Include total count of results in response. Set to true to include @odata.count in response.",
            Required = false,
            Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean }
        };

        private static OpenApiParameter CreateSearchParameter() => new()
        {
            Name = "$search",
            In = ParameterLocation.Query,
            Description = "Free-text search across entity properties.",
            Required = false,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        };

        private static OpenApiParameter CreateFormatParameter() => new()
        {
            Name = "$format",
            In = ParameterLocation.Query,
            Description = "Specify response format. Examples: application/json, application/json;odata.metadata=minimal",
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
        };

        private static string? DeriveSelectExample(IEdmEntityType entityType)
        {
            var names = entityType.StructuralProperties()
                .Select(p => p.Name)
                .Take(3)
                .ToList();

            return names.Count > 0 ? string.Join(",", names) : null;
        }

        private static string? DeriveExpandExample(IEdmEntityType entityType)
        {
            var names = entityType.NavigationProperties()
                .Select(n => n.Name)
                .Take(3)
                .ToList();

            return names.Count > 0 ? string.Join(",", names) : null;
        }

        private static string? DeriveOrderByExample(IEdmEntityType entityType)
        {
            var sortableProperties = entityType.StructuralProperties()
                .Where(IsSortablePrimitiveProperty)
                .ToList();

            if (sortableProperties.Count == 0)
            {
                return null;
            }

            var keyNames = new HashSet<string>(entityType.Key().Select(k => k.Name), StringComparer.OrdinalIgnoreCase);
            var preferred = sortableProperties.FirstOrDefault(p => !keyNames.Contains(p.Name)) ?? sortableProperties[0];
            return $"{preferred.Name} asc";
        }

        private static string? DeriveFilterExample(IEdmEntityType entityType)
        {
            var primitiveProperties = entityType.StructuralProperties()
                .Where(p => p.Type.IsPrimitive())
                .ToList();

            var stringProp = primitiveProperties.FirstOrDefault(p => p.Type.PrimitiveKind() == EdmPrimitiveTypeKind.String);
            if (stringProp != null)
            {
                return $"{stringProp.Name} eq 'sample'";
            }

            var numericProp = primitiveProperties.FirstOrDefault(p => IsNumericPrimitive(p.Type.PrimitiveKind()));
            if (numericProp != null)
            {
                return $"{numericProp.Name} gt 0";
            }

            var boolProp = primitiveProperties.FirstOrDefault(p => p.Type.PrimitiveKind() == EdmPrimitiveTypeKind.Boolean);
            if (boolProp != null)
            {
                return $"{boolProp.Name} eq true";
            }

            return null;
        }

        private static bool IsSortablePrimitiveProperty(IEdmStructuralProperty property)
        {
            if (!property.Type.IsPrimitive())
            {
                return false;
            }

            var kind = property.Type.PrimitiveKind();
            return kind is not (EdmPrimitiveTypeKind.Stream or EdmPrimitiveTypeKind.Binary or EdmPrimitiveTypeKind.None);
        }

        private static bool IsNumericPrimitive(EdmPrimitiveTypeKind kind) => kind is
            EdmPrimitiveTypeKind.Byte or
            EdmPrimitiveTypeKind.SByte or
            EdmPrimitiveTypeKind.Int16 or
            EdmPrimitiveTypeKind.Int32 or
            EdmPrimitiveTypeKind.Int64 or
            EdmPrimitiveTypeKind.Single or
            EdmPrimitiveTypeKind.Double or
            EdmPrimitiveTypeKind.Decimal;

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

        private static void AddParametersToOperation(
            OpenApiOperation operation,
            List<(string Name, IOpenApiParameter Parameter)> queryParameters,
            bool reconcileExistingParameters)
        {
            var operationParameters = operation.Parameters ??= [];

            if (reconcileExistingParameters && operationParameters.Count > 0)
            {
                for (var i = operationParameters.Count - 1; i >= 0; i--)
                {
                    var existing = operationParameters[i];
                    if ((existing.In == null || existing.In == ParameterLocation.Query)
                        && !string.IsNullOrEmpty(existing.Name)
                        && ManagedQueryParameterNames.Contains(existing.Name))
                    {
                        operationParameters.RemoveAt(i);
                    }
                }
            }

            if (queryParameters.Count == 0)
            {
                return;
            }

            HashSet<string>? existingNames = null;

            if (operationParameters.Count > 0)
            {
                existingNames = new HashSet<string>(operationParameters.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var existing in operationParameters)
                {
                    if (!string.IsNullOrEmpty(existing.Name))
                    {
                        existingNames.Add(existing.Name);
                    }
                }
            }

            foreach (var (name, parameter) in queryParameters)
            {
                if (existingNames == null || !existingNames.Contains(name))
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

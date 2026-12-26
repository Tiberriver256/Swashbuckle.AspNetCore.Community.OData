// -----------------------------------------------------------------------------
// <copyright file="ODataEndpointMetadataEnricher.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.OpenApi
{
    /// <summary>
    /// Bridges ASP.NET Core endpoint metadata (security, authorization, XML docs, obsolete,
    /// tags, response types, and <see cref="EnableQueryAttribute"/>) onto generated OData OpenAPI documents.
    /// </summary>
    internal static class ODataEndpointMetadataEnricher
    {
        private static readonly ConcurrentDictionary<string, CachedXmlDocumentation> XmlDocCache = new(StringComparer.Ordinal);

        internal static void ApplySecurityConfiguration(
            OpenApiDocument document,
            SwaggerGeneratorOptions? swaggerGenOptions)
        {
            if (swaggerGenOptions == null)
            {
                return;
            }

            var addedSchemes = false;

            if (swaggerGenOptions.SecuritySchemes is { Count: > 0 })
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);

                foreach (var entry in swaggerGenOptions.SecuritySchemes)
                {
                    if (!document.Components.SecuritySchemes.ContainsKey(entry.Key))
                    {
                        document.Components.SecuritySchemes[entry.Key] = entry.Value;
                        addedSchemes = true;
                    }
                }
            }

            if (addedSchemes)
            {
                document.RegisterComponents();
            }

            if (swaggerGenOptions.SecurityRequirements is { Count: > 0 })
            {
                document.Security ??= [];

                foreach (var requirementFactory in swaggerGenOptions.SecurityRequirements)
                {
                    var requirement = requirementFactory?.Invoke(document);
                    if (requirement != null)
                    {
                        document.Security.Add(requirement);
                    }
                }
            }
        }

        internal static Dictionary<string, ODataQueryEndpointPolicy> EnrichFromEndpoints(
            OpenApiDocument document,
            EndpointDataSource endpointDataSource,
            string normalizedRoutePrefix,
            IList<string>? xmlDocumentationPaths,
            Func<HttpMethod, string, IReadOnlyDictionary<string, IOpenApiParameter>, OpenApiOperation> createDefaultOperation,
            Func<IOpenApiPathItem, Dictionary<string, IOpenApiParameter>> extractKnownPathParameters)
        {
            var queryPolicies = new Dictionary<string, ODataQueryEndpointPolicy>(StringComparer.OrdinalIgnoreCase);

            if (document.Paths == null || document.Paths.Count == 0)
            {
                return queryPolicies;
            }

            var normalizedPathLookup = BuildNormalizedPathLookup(document.Paths);
            var explicitXmlDocs = LoadXmlDocuments(xmlDocumentationPaths);
            var addedTags = false;

            foreach (var endpoint in endpointDataSource.Endpoints)
            {
                var metadata = endpoint.Metadata.GetMetadata<IODataRoutingMetadata>();
                if (metadata == null)
                {
                    continue;
                }

                var endpointPrefix = ODataEndpointPathProvider.NormalizePrefix(metadata.Prefix);
                if (!string.Equals(endpointPrefix, normalizedRoutePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (endpoint is not RouteEndpoint routeEndpoint)
                {
                    continue;
                }

                var rawText = routeEndpoint.RoutePattern.RawText;
                if (string.IsNullOrWhiteSpace(rawText))
                {
                    continue;
                }

                var pathTemplate = ODataEndpointPathProvider.RemovePrefixSegment(rawText, endpointPrefix);
                if (!TryResolvePathItem(document.Paths, normalizedPathLookup, pathTemplate, out var matchedPathKey, out var pathItem)
                    || pathItem.Operations is not { } pathOperations)
                {
                    continue;
                }

                var knownPathParams = extractKnownPathParameters(pathItem);

                foreach (var method in GetHttpMethods(endpoint))
                {
                    var operationType = ParseHttpMethod(method);
                    if (operationType == null)
                    {
                        continue;
                    }

                    if (!pathOperations.TryGetValue(operationType, out var operation) || operation == null)
                    {
                        operation = createDefaultOperation(operationType, matchedPathKey, knownPathParams);
                        pathOperations[operationType] = operation;
                    }

                    EnrichOperation(document, routeEndpoint, operation, explicitXmlDocs, ref addedTags);

                    if (operationType == HttpMethod.Get)
                    {
                        var policy = ExtractEnableQueryPolicy(routeEndpoint);
                        if (policy != null)
                        {
                            queryPolicies[matchedPathKey] = policy;
                        }
                    }
                }
            }

            if (addedTags)
            {
                document.RegisterComponents();
            }

            return queryPolicies;
        }

        internal static string BuildXmlMethodMemberId(MethodInfo methodInfo)
        {
            var declaringType = methodInfo.DeclaringType;
            var typeName = declaringType != null ? FormatXmlTypeName(declaringType, isParameterType: false) : string.Empty;
            var methodName = methodInfo.Name;
            if (methodInfo.IsGenericMethodDefinition || methodInfo.IsGenericMethod)
            {
                var genericArgs = methodInfo.GetGenericArguments();
                if (genericArgs.Length > 0)
                {
                    methodName = $"{methodName}``{genericArgs.Length}";
                }
            }

            var parameters = methodInfo.GetParameters();
            if (parameters.Length == 0)
            {
                return $"M:{typeName}.{methodName}";
            }

            var paramTypes = string.Join(",", parameters.Select(p => FormatXmlTypeName(p.ParameterType, isParameterType: true)));
            return $"M:{typeName}.{methodName}({paramTypes})";
        }

        private static void EnrichOperation(
            OpenApiDocument document,
            RouteEndpoint routeEndpoint,
            OpenApiOperation operation,
            List<CachedXmlDocumentation> explicitXmlDocs,
            ref bool addedTags)
        {
            var descriptor = routeEndpoint.Metadata.GetMetadata<ControllerActionDescriptor>();

            ApplyAuthorizationMetadata(document, routeEndpoint, operation);
            ApplyXmlDocumentation(descriptor, operation, explicitXmlDocs);
            ApplyObsoleteMetadata(routeEndpoint, descriptor, operation);
            ApplyTagsMetadata(document, routeEndpoint, operation, ref addedTags);
            ApplyProducesResponseTypeMetadata(routeEndpoint, descriptor, operation);
        }

        private static void ApplyAuthorizationMetadata(
            OpenApiDocument document,
            RouteEndpoint routeEndpoint,
            OpenApiOperation operation)
        {
            var hasAllowAnonymous = routeEndpoint.Metadata.GetMetadata<IAllowAnonymous>() != null;
            var hasAuthorize = routeEndpoint.Metadata.GetMetadata<IAuthorizeData>() != null;

            if (!hasAuthorize || hasAllowAnonymous)
            {
                return;
            }

            if (document.Components?.SecuritySchemes is { Count: > 0 } securitySchemes
                && (operation.Security == null || operation.Security.Count == 0))
            {
                operation.Security ??= [];
                foreach (var schemeId in securitySchemes.Keys)
                {
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(schemeId, document)] = []
                    });
                }
            }

            operation.Responses ??= [];
            if (!operation.Responses.ContainsKey("401"))
            {
                operation.Responses["401"] = new OpenApiResponse { Description = "Unauthorized" };
            }

            if (!operation.Responses.ContainsKey("403"))
            {
                operation.Responses["403"] = new OpenApiResponse { Description = "Forbidden" };
            }
        }

        private static void ApplyXmlDocumentation(
            ControllerActionDescriptor? descriptor,
            OpenApiOperation operation,
            List<CachedXmlDocumentation> explicitXmlDocs)
        {
            if (descriptor?.MethodInfo == null)
            {
                return;
            }

            var exactId = BuildXmlMethodMemberId(descriptor.MethodInfo);
            var simpleId = StripParameterList(exactId);

            if (TryFindXmlDocEntry(explicitXmlDocs, exactId, simpleId, out var entry))
            {
                ApplyXmlDocEntry(operation, entry);
                return;
            }

            var assemblyLocation = descriptor.ControllerTypeInfo.Assembly.Location;
            if (!string.IsNullOrWhiteSpace(assemblyLocation))
            {
                var autoXmlPath = Path.ChangeExtension(assemblyLocation, ".xml");
                var autoDoc = TryLoadXmlDocumentation(autoXmlPath);
                if (autoDoc != null && autoDoc.TryGetMember(exactId, simpleId, out entry))
                {
                    ApplyXmlDocEntry(operation, entry);
                }
            }
        }

        private static void ApplyXmlDocEntry(OpenApiOperation operation, XmlDocEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.Summary))
            {
                operation.Summary = entry.Summary;
            }

            if (!string.IsNullOrWhiteSpace(entry.Remarks))
            {
                operation.Description = entry.Remarks;
            }
        }

        private static void ApplyObsoleteMetadata(
            RouteEndpoint routeEndpoint,
            ControllerActionDescriptor? descriptor,
            OpenApiOperation operation)
        {
            var isObsolete = routeEndpoint.Metadata.GetMetadata<ObsoleteAttribute>() != null
                || (descriptor != null
                    && (descriptor.MethodInfo.IsDefined(typeof(ObsoleteAttribute), inherit: true)
                        || descriptor.ControllerTypeInfo.IsDefined(typeof(ObsoleteAttribute), inherit: true)));

            if (isObsolete)
            {
                operation.Deprecated = true;
            }
        }

        private static void ApplyTagsMetadata(
            OpenApiDocument document,
            RouteEndpoint routeEndpoint,
            OpenApiOperation operation,
            ref bool addedTags)
        {
            var tagsMetadata = routeEndpoint.Metadata.GetOrderedMetadata<ITagsMetadata>();
            if (tagsMetadata.Count == 0)
            {
                return;
            }

            var tagNames = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var metadata in tagsMetadata)
            {
                foreach (var tag in metadata.Tags)
                {
                    if (!string.IsNullOrWhiteSpace(tag) && seen.Add(tag))
                    {
                        tagNames.Add(tag);
                    }
                }
            }

            if (tagNames.Count == 0)
            {
                return;
            }

            document.Tags ??= new HashSet<OpenApiTag>();
            var existingDocTagNames = new HashSet<string>(
                document.Tags.Where(t => !string.IsNullOrEmpty(t.Name)).Select(t => t.Name ?? string.Empty),
                StringComparer.Ordinal);

            var opTags = new HashSet<OpenApiTagReference>();
            foreach (var tagName in tagNames)
            {
                if (existingDocTagNames.Add(tagName))
                {
                    document.Tags.Add(new OpenApiTag { Name = tagName });
                    addedTags = true;
                }

                opTags.Add(new OpenApiTagReference(tagName, document));
            }

            operation.Tags = opTags;
        }

        private static void ApplyProducesResponseTypeMetadata(
            RouteEndpoint routeEndpoint,
            ControllerActionDescriptor? descriptor,
            OpenApiOperation operation)
        {
            var providers = new List<IApiResponseMetadataProvider>();
            providers.AddRange(routeEndpoint.Metadata.GetOrderedMetadata<IApiResponseMetadataProvider>());

            if (providers.Count == 0 && descriptor?.MethodInfo != null)
            {
                providers.AddRange(descriptor.MethodInfo.GetCustomAttributes(inherit: true).OfType<IApiResponseMetadataProvider>());
            }

            if (providers.Count == 0)
            {
                return;
            }

            operation.Responses ??= [];
            foreach (var provider in providers)
            {
                if (provider.StatusCode <= 0)
                {
                    continue;
                }

                var statusCodeKey = provider.StatusCode.ToString(CultureInfo.InvariantCulture);
                if (!operation.Responses.ContainsKey(statusCodeKey))
                {
                    var reasonPhrase = ReasonPhrases.GetReasonPhrase(provider.StatusCode);
                    operation.Responses[statusCodeKey] = new OpenApiResponse
                    {
                        Description = !string.IsNullOrEmpty(reasonPhrase) ? reasonPhrase : $"Status {statusCodeKey}"
                    };
                }
            }
        }

        private static ODataQueryEndpointPolicy? ExtractEnableQueryPolicy(RouteEndpoint routeEndpoint)
        {
            var enableQuery = routeEndpoint.Metadata.GetMetadata<EnableQueryAttribute>();
            if (enableQuery == null)
            {
                var descriptor = routeEndpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
                if (descriptor != null)
                {
                    enableQuery = descriptor.MethodInfo.GetCustomAttribute<EnableQueryAttribute>(inherit: true)
                        ?? descriptor.ControllerTypeInfo.GetCustomAttribute<EnableQueryAttribute>(inherit: true);
                }
            }

            if (enableQuery == null)
            {
                return null;
            }

            return new ODataQueryEndpointPolicy(
                enableQuery.AllowedQueryOptions,
                enableQuery.MaxTop > 0 ? enableQuery.MaxTop : null,
                enableQuery.PageSize > 0 ? enableQuery.PageSize : null);
        }

        private static Dictionary<string, (string PathKey, IOpenApiPathItem PathItem)> BuildNormalizedPathLookup(OpenApiPaths paths)
        {
            var lookup = new Dictionary<string, (string PathKey, IOpenApiPathItem PathItem)>(paths.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in paths)
            {
                if (entry.Value == null)
                {
                    continue;
                }

                var normalizedKey = NormalizeTemplateParameters(entry.Key);
                lookup.TryAdd(normalizedKey, (entry.Key, entry.Value));
            }

            return lookup;
        }

        private static bool TryResolvePathItem(
            OpenApiPaths paths,
            Dictionary<string, (string PathKey, IOpenApiPathItem PathItem)> normalizedLookup,
            string pathTemplate,
            out string matchedPathKey,
            [NotNullWhen(true)] out IOpenApiPathItem? pathItem)
        {
            if (paths.TryGetValue(pathTemplate, out var direct) && direct != null)
            {
                matchedPathKey = pathTemplate;
                pathItem = direct;
                return true;
            }

            var normalized = NormalizeTemplateParameters(pathTemplate);
            if (normalizedLookup.TryGetValue(normalized, out var match))
            {
                matchedPathKey = match.PathKey;
                pathItem = match.PathItem;
                return true;
            }

            matchedPathKey = string.Empty;
            pathItem = null;
            return false;
        }

        private static string NormalizeTemplateParameters(string pathTemplate)
        {
            var sb = new StringBuilder(pathTemplate.Length);
            var insideBrace = false;

            foreach (var ch in pathTemplate)
            {
                if (ch == '{')
                {
                    insideBrace = true;
                    sb.Append('{');
                }
                else if (ch == '}')
                {
                    insideBrace = false;
                    sb.Append('}');
                }
                else if (!insideBrace)
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static List<CachedXmlDocumentation> LoadXmlDocuments(IList<string>? xmlDocumentationPaths)
        {
            var docs = new List<CachedXmlDocumentation>();
            if (xmlDocumentationPaths == null || xmlDocumentationPaths.Count == 0)
            {
                return docs;
            }

            foreach (var path in xmlDocumentationPaths)
            {
                var doc = TryLoadXmlDocumentation(path);
                if (doc != null)
                {
                    docs.Add(doc);
                }
            }

            return docs;
        }

        private static CachedXmlDocumentation? TryLoadXmlDocumentation(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return null;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }

            if (!File.Exists(fullPath))
            {
                return null;
            }

            var lastWriteUtc = File.GetLastWriteTimeUtc(fullPath);
            if (XmlDocCache.TryGetValue(fullPath, out var cached) && cached.LastWriteTimeUtc == lastWriteUtc)
            {
                return cached;
            }

            try
            {
                var xdoc = XDocument.Load(fullPath);
                var exactMembers = new Dictionary<string, XmlDocEntry>(StringComparer.Ordinal);
                var simpleFallbacks = new Dictionary<string, XmlDocEntry?>(StringComparer.Ordinal);

                var members = xdoc.Root?.Element("members")?.Elements("member");
                if (members != null)
                {
                    foreach (var member in members)
                    {
                        var name = member.Attribute("name")?.Value;
                        if (string.IsNullOrWhiteSpace(name) || !name.StartsWith("M:", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var summary = ExtractElementText(member.Element("summary"));
                        var remarks = ExtractElementText(member.Element("remarks"));
                        if (string.IsNullOrWhiteSpace(summary) && string.IsNullOrWhiteSpace(remarks))
                        {
                            continue;
                        }

                        var entry = new XmlDocEntry(summary, remarks);
                        exactMembers[name] = entry;

                        var simpleKey = StripParameterList(name);
                        simpleFallbacks[simpleKey] = simpleFallbacks.ContainsKey(simpleKey) ? null : entry;
                    }
                }

                var loaded = new CachedXmlDocumentation(lastWriteUtc, exactMembers, simpleFallbacks);
                XmlDocCache[fullPath] = loaded;
                return loaded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
            {
                return null;
            }
        }

        private static bool TryFindXmlDocEntry(
            List<CachedXmlDocumentation> docs,
            string exactId,
            string simpleId,
            out XmlDocEntry entry)
        {
            foreach (var doc in docs)
            {
                if (doc.TryGetMember(exactId, simpleId, out entry))
                {
                    return true;
                }
            }

            entry = default;
            return false;
        }

        private static string? ExtractElementText(XElement? element)
        {
            if (element == null)
            {
                return null;
            }

            var sb = new StringBuilder();
            AppendXmlNodeText(element, sb);
            var collapsed = CollapseWhitespace(sb.ToString());
            return collapsed.Length > 0 ? collapsed : null;
        }

        private static void AppendXmlNodeText(XElement element, StringBuilder sb)
        {
            foreach (var node in element.Nodes())
            {
                if (node is XText textNode)
                {
                    sb.Append(textNode.Value);
                }
                else if (node is XElement child)
                {
                    var localName = child.Name.LocalName;
                    if (string.Equals(localName, "see", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(localName, "seealso", StringComparison.OrdinalIgnoreCase))
                    {
                        var cref = child.Attribute("cref")?.Value;
                        if (!string.IsNullOrWhiteSpace(cref))
                        {
                            var colonIndex = cref.IndexOf(':');
                            var symbol = colonIndex >= 0 ? cref[(colonIndex + 1)..] : cref;
                            var dotIndex = symbol.LastIndexOf('.');
                            sb.Append(dotIndex >= 0 ? symbol[(dotIndex + 1)..] : symbol);
                        }
                        else if (!string.IsNullOrWhiteSpace(child.Value))
                        {
                            sb.Append(child.Value);
                        }
                    }
                    else if (string.Equals(localName, "paramref", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(localName, "typeparamref", StringComparison.OrdinalIgnoreCase))
                    {
                        var refName = child.Attribute("name")?.Value;
                        if (!string.IsNullOrWhiteSpace(refName))
                        {
                            sb.Append(refName);
                        }
                    }
                    else
                    {
                        AppendXmlNodeText(child, sb);
                    }
                }
            }
        }

        private static string CollapseWhitespace(string value)
        {
            var sb = new StringBuilder(value.Length);
            var inWhitespace = false;

            foreach (var ch in value)
            {
                if (char.IsWhiteSpace(ch))
                {
                    if (!inWhitespace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    inWhitespace = true;
                }
                else
                {
                    sb.Append(ch);
                    inWhitespace = false;
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string StripParameterList(string memberId)
        {
            var parenIndex = memberId.IndexOf('(');
            return parenIndex >= 0 ? memberId[..parenIndex] : memberId;
        }

        private static string FormatXmlTypeName(Type type, bool isParameterType)
        {
            if (type.IsByRef)
            {
                return $"{FormatXmlTypeName(type.GetElementType() ?? type, isParameterType)}@";
            }

            if (type.IsArray)
            {
                var rank = type.GetArrayRank();
                var suffix = rank == 1 ? "[]" : $"[{new string(',', rank - 1)}]";
                return $"{FormatXmlTypeName(type.GetElementType() ?? type, isParameterType)}{suffix}";
            }

            if (type.IsGenericParameter)
            {
                return type.DeclaringMethod != null
                    ? $"``{type.GenericParameterPosition}"
                    : $"`{type.GenericParameterPosition}";
            }

            if (type.IsGenericType)
            {
                var genericDef = type.GetGenericTypeDefinition();
                var baseFullName = (genericDef.FullName ?? genericDef.Name).Replace('+', '.');
                if (!isParameterType)
                {
                    return baseFullName;
                }

                var tickIndex = baseFullName.IndexOf('`');
                var unmangled = tickIndex >= 0 ? baseFullName[..tickIndex] : baseFullName;
                var args = string.Join(",", type.GetGenericArguments().Select(a => FormatXmlTypeName(a, isParameterType: true)));
                return $"{unmangled}{{{args}}}";
            }

            return (type.FullName ?? type.Name).Replace('+', '.');
        }

        private static IEnumerable<string> GetHttpMethods(Endpoint endpoint)
        {
            var metadata = endpoint.Metadata.GetMetadata<HttpMethodMetadata>();
            return metadata != null ? metadata.HttpMethods : ["GET"];
        }

        private static HttpMethod? ParseHttpMethod(string method) => method.ToUpperInvariant() switch
        {
            "GET" => HttpMethod.Get,
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "PATCH" => HttpMethod.Patch,
            "DELETE" => HttpMethod.Delete,
            "HEAD" => HttpMethod.Head,
            "OPTIONS" => HttpMethod.Options,
            _ => null
        };

        private readonly record struct XmlDocEntry(string? Summary, string? Remarks);

        private sealed class CachedXmlDocumentation(
            DateTime lastWriteTimeUtc,
            Dictionary<string, XmlDocEntry> exactMembers,
            Dictionary<string, XmlDocEntry?> simpleFallbacks)
        {
            public DateTime LastWriteTimeUtc { get; } = lastWriteTimeUtc;

            public bool TryGetMember(string exactId, string simpleId, out XmlDocEntry entry)
            {
                if (exactMembers.TryGetValue(exactId, out entry))
                {
                    return true;
                }

                if (simpleFallbacks.TryGetValue(simpleId, out var fallback) && fallback.HasValue)
                {
                    entry = fallback.Value;
                    return true;
                }

                entry = default;
                return false;
            }
        }
    }
}

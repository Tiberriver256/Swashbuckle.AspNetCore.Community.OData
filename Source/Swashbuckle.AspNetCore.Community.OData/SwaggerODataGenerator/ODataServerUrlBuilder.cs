// -----------------------------------------------------------------------------
// <copyright file="ODataServerUrlBuilder.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;

namespace Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator
{
    /// <summary>
    /// Builds normalized OpenAPI server URLs and OData service root URIs.
    /// </summary>
    internal static class ODataServerUrlBuilder
    {
        internal static Uri BuildServiceRoot(string? host, string? basePath, string? routePrefix)
        {
            var scheme = "https";
            var hostName = "localhost";
            var port = -1;

            if (!string.IsNullOrWhiteSpace(host))
            {
                var trimmedHost = host.Trim();
                if (trimmedHost.Contains("://", StringComparison.Ordinal)
                    && Uri.TryCreate(trimmedHost, UriKind.Absolute, out var absoluteHost))
                {
                    scheme = absoluteHost.Scheme;
                    hostName = absoluteHost.Host;
                    port = absoluteHost.IsDefaultPort ? -1 : absoluteHost.Port;
                }
                else if (Uri.TryCreate($"https://{trimmedHost}", UriKind.Absolute, out var hostWithDefaultScheme))
                {
                    hostName = hostWithDefaultScheme.Host;
                    port = hostWithDefaultScheme.IsDefaultPort ? -1 : hostWithDefaultScheme.Port;
                }
            }

            var combinedPath = BuildRelativePath(basePath, routePrefix);

            return new UriBuilder(scheme, hostName, port)
            {
                Path = combinedPath
            }.Uri;
        }

        internal static string BuildServerUrl(string? host, string? basePath, string? routePrefix)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return BuildRelativePath(basePath, routePrefix);
            }

            return BuildServiceRoot(host, basePath, routePrefix).AbsoluteUri;
        }

        internal static string BuildRelativePath(string? basePath, string? routePrefix)
        {
            var pathParts = new List<string>(2);
            var normalizedBasePath = ODataEndpointPathProvider.NormalizePrefix(basePath);
            if (normalizedBasePath.Length > 0)
            {
                pathParts.Add(normalizedBasePath);
            }

            var normalizedPrefix = ODataEndpointPathProvider.NormalizePrefix(routePrefix);
            if (normalizedPrefix.Length > 0)
            {
                pathParts.Add(normalizedPrefix);
            }

            return pathParts.Count == 0
                ? "/"
                : "/" + string.Join('/', pathParts);
        }
    }
}

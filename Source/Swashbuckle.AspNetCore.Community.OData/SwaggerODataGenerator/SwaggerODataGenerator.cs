using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Microsoft.OpenApi.OData;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Swagger;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection
{
    /// <summary>
    /// The Swagger generator for OData Edm Models.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="SwaggerODataGenerator"/> class.
    /// </remarks>
    /// <param name="options">The options configured during startup.</param>
    public class SwaggerODataGenerator(IOptions<SwaggerODataGeneratorOptions> options)
        : ISwaggerProvider, IAsyncSwaggerProvider
    {
        /// <summary>
        /// Options for the swagger generator.
        /// </summary>
        private readonly SwaggerODataGeneratorOptions options =
            options.Value ?? new SwaggerODataGeneratorOptions();

        /// <inheritdoc/>
        public OpenApiDocument GetSwagger(
            string documentName,
            string? host = null,
            string? basePath = null
        )
        {
            if (!this.options.SwaggerDocs.TryGetValue(documentName, out var info))
            {
                throw new UnknownSwaggerDocument(
                    documentName,
                    this.options.SwaggerDocs.Select(d => d.Key)
                );
            }

            if (!this.TryResolveEdmModel(info.OdataRoute, out var edmModel))
            {
                throw new UnknownODataEdm(
                    info.OdataRoute,
                    this.options.EdmModels.Select(d => d.Key)
                );
            }

            var convertSettings = new OpenApiConvertSettings
            {
                ServiceRoot = ODataServerUrlBuilder.BuildServiceRoot(host, basePath, info.OdataRoute),
                PathProvider = SafeODataPathProvider.Wrap(provider: null)
            };

            this.options.ConfigureOpenApiConvertSettings?.Invoke(convertSettings);
            convertSettings.PathProvider = SafeODataPathProvider.Wrap(convertSettings.PathProvider);

            var document = edmModel.ConvertToOpenApi(convertSettings);
            document.Info = info.ApiInfo != null ? new OpenApiInfo(info.ApiInfo) : new OpenApiInfo();
            document.Servers =
            [
                new OpenApiServer
                {
                    Url = ODataServerUrlBuilder.BuildServerUrl(host, basePath, info.OdataRoute)
                }
            ];

            return document;
        }

        /// <inheritdoc/>
        public Task<OpenApiDocument> GetSwaggerAsync(
            string documentName,
            string? host = null,
            string? basePath = null
        ) => Task.FromResult(this.GetSwagger(documentName, host, basePath));

        private bool TryResolveEdmModel(string odataRoute, out IEdmModel edmModel)
        {
            if (this.options.EdmModels.TryGetValue(odataRoute, out var directModel))
            {
                edmModel = directModel;
                return true;
            }

            var normalizedRoute = ODataEndpointPathProvider.NormalizePrefix(odataRoute);
            foreach (var entry in this.options.EdmModels)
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

        private sealed class UnknownODataEdm(
            string documentName,
            IEnumerable<string> knownEdmModels
        )
            : InvalidOperationException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Unknown EdmModel document - \"{0}\". Known EdmModels: {1}",
                    documentName,
                    string.Join(",", knownEdmModels.Select(x => $"\"{x}\""))
                )
            )
        { }
    }
}

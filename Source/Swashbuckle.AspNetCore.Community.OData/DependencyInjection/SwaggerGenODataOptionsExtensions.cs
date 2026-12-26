using System;
using Microsoft.OpenApi;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection
{
    /// <summary>
    /// Static methods for working with <see cref="SwaggerGenODataOptions"/> class.
    /// </summary>
    public static class SwaggerGenODataOptionsExtensions
    {
        /// <summary>
        /// Define one or more EdmModels to be created by the Swagger generator.
        /// </summary>
        /// <param name="swaggerGenODataOptions">The options to modify.</param>
        /// <param name="name">A URI-friendly name that uniquely identifies the document.</param>
        /// <param name="odataRoute">The OData routes this information is associated with.</param>
        /// <param name="info">Global metadata to be included in the Swagger output.</param>
        public static void SwaggerDoc(
            this SwaggerGenODataOptions swaggerGenODataOptions,
            string name,
            string odataRoute,
            OpenApiInfo info
        ) =>
            swaggerGenODataOptions.SwaggerGeneratorODataOptions.SwaggerDocs[name] = (odataRoute, info);

        /// <summary>
        /// Adds an XML documentation file to enrich generated OData operations with summary and remarks text.
        /// </summary>
        /// <param name="swaggerGenODataOptions">The options to modify.</param>
        /// <param name="filePath">The path to the XML documentation file.</param>
        /// <returns>The modified options instance.</returns>
        public static SwaggerGenODataOptions IncludeXmlComments(
            this SwaggerGenODataOptions swaggerGenODataOptions,
            string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("XML documentation file path cannot be null or whitespace.", nameof(filePath));
            }

            swaggerGenODataOptions.SwaggerGeneratorODataOptions.XmlDocumentationPaths.Add(filePath);
            return swaggerGenODataOptions;
        }
    }
}

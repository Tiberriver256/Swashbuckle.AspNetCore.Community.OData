using System;
using System.Collections.Generic;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Microsoft.OpenApi.OData;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection
{
    /// <summary>
    /// Options required to generate Swagger from your OData API.
    /// </summary>
    public class SwaggerODataGeneratorOptions
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SwaggerODataGeneratorOptions"/> class.
        /// </summary>
        public SwaggerODataGeneratorOptions()
        {
            this.SwaggerDocs = new Dictionary<string, (string, OpenApiInfo)>();
            this.EdmModels = new Dictionary<string, IEdmModel>();
            this.QueryOptionsSettings = new ODataQueryOptionsSettings();
        }

        /// <summary>
        /// Gets or sets swagger documents that have been parsed from the OData Edm Models.
        /// </summary>
        public IDictionary<string, (string OdataRoute, OpenApiInfo ApiInfo)> SwaggerDocs { get; set; }

        /// <summary>
        /// Gets or sets OData Edm Models.
        /// </summary>
        public IDictionary<string, IEdmModel> EdmModels { get; set; }

        /// <summary>
        /// Gets or sets settings for generated OData query options.
        /// </summary>
        public ODataQueryOptionsSettings QueryOptionsSettings { get; set; }

        /// <summary>
        /// Gets the XML documentation file paths used to populate operation summaries and descriptions.
        /// </summary>
        public IList<string> XmlDocumentationPaths { get; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether generated OpenAPI documents are cached
        /// until the endpoint data source, EDM model, or generator options change. Default: true.
        /// </summary>
        public bool EnableDocumentCaching { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to synthesize additional OData property,
        /// raw value ($value), and navigation reference ($ref) paths beyond those produced by
        /// Microsoft.OpenApi.OData. Default: false.
        /// </summary>
        public bool GenerateAdditionalODataPaths { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether non-OData ASP.NET Core endpoints should be merged
        /// into generated OData OpenAPI documents. Default: false.
        /// </summary>
        public bool MergeNonODataEndpoints { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether shared OData query parameters should be emitted
        /// under <c>components.parameters</c> and referenced via <c>$ref</c>. Default: false.
        /// </summary>
        public bool UseComponentQueryParameters { get; set; }

        /// <summary>
        /// Gets or sets an optional callback to customize <see cref="OpenApiConvertSettings"/>
        /// used during EDM-to-OpenAPI conversion.
        /// </summary>
        public Action<OpenApiConvertSettings>? ConfigureOpenApiConvertSettings { get; set; }
    }
}

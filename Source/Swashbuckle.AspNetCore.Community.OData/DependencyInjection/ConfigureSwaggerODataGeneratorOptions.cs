using System.Collections.Generic;
using Microsoft.AspNetCore.OData;
using Microsoft.Extensions.Options;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection
{
    /// <summary>
    /// The service used for configuring <see cref="SwaggerODataGeneratorOptions"/>.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="ConfigureSwaggerODataGeneratorOptions"/> class.
    /// </remarks>
    /// <param name="opts">Options injected.</param>
    /// <param name="odataOpts">OData options.</param>
    public class ConfigureSwaggerODataGeneratorOptions(
        IOptions<SwaggerGenODataOptions> opts,
        IOptions<ODataOptions> odataOpts
    ) : IConfigureOptions<SwaggerODataGeneratorOptions>
    {
        private readonly ODataOptions odataOptions = odataOpts.Value;
        private readonly SwaggerGenODataOptions options = opts.Value;

        /// <summary>
        /// Clones the options provided in <see cref="SwaggerGenODataOptions"/> into an instance of <see cref="SwaggerODataGeneratorOptions"/>.
        /// </summary>
        /// <param name="options">Target <see cref="SwaggerODataGeneratorOptions"/>.</param>
        public void Configure(SwaggerODataGeneratorOptions options)
        {
            DeepCopy(this.options.SwaggerGeneratorODataOptions, options);

            options.EdmModels ??= new Dictionary<string, IEdmModel>();

            foreach (var route in this.odataOptions.RouteComponents)
            {
                if (!options.EdmModels.ContainsKey(route.Key))
                {
                    options.EdmModels.Add(route.Key, route.Value.EdmModel);
                }
            }
        }

        private static void DeepCopy(
            SwaggerODataGeneratorOptions source,
            SwaggerODataGeneratorOptions target
        )
        {
            var clonedDocs = new Dictionary<string, (string OdataRoute, OpenApiInfo ApiInfo)>(source.SwaggerDocs.Count);
            foreach (var entry in source.SwaggerDocs)
            {
                var clonedInfo = entry.Value.ApiInfo != null
                    ? new OpenApiInfo(entry.Value.ApiInfo)
                    : new OpenApiInfo();
                clonedDocs[entry.Key] = (entry.Value.OdataRoute, clonedInfo);
            }

            target.SwaggerDocs = clonedDocs;
            target.EdmModels = new Dictionary<string, IEdmModel>(source.EdmModels);
            target.QueryOptionsSettings = source.QueryOptionsSettings?.Clone() ?? new ODataQueryOptionsSettings();
            target.EnableDocumentCaching = source.EnableDocumentCaching;
            target.GenerateAdditionalODataPaths = source.GenerateAdditionalODataPaths;
            target.ConfigureOpenApiConvertSettings = source.ConfigureOpenApiConvertSettings;
        }
    }
}

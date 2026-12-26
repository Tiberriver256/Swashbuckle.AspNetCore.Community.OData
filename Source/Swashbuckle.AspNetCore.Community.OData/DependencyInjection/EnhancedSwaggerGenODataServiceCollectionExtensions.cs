// -----------------------------------------------------------------------------
// <copyright file="EnhancedSwaggerGenODataServiceCollectionExtensions.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Microsoft.OpenApi.OData;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection
{
    /// <summary>
    /// Enhanced extension methods for adding OData Swagger support with endpoint routing integration.
    /// </summary>
    public static class EnhancedSwaggerGenODataServiceCollectionExtensions
    {
        /// <summary>
        /// Adds enhanced Swagger support for OData that uses actual endpoint routing data
        /// to produce accurate OpenAPI documentation with full OData query support.
        /// </summary>
        /// <param name="services">The service collection.</param>
        /// <param name="setupAction">Configuration action for OData Swagger options.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddEnhancedSwaggerGenOData(
            this IServiceCollection services,
            Action<SwaggerGenODataOptions>? setupAction = null)
        {
            services.AddOptions<SwaggerGenODataOptions>();

            if (setupAction != null)
            {
                services.Configure(setupAction);
            }

            services.AddTransient<
                IConfigureOptions<SwaggerODataGeneratorOptions>,
                ConfigureSwaggerODataGeneratorOptions
            >();

            services.TryAddSingleton<ODataSwaggerDocumentCache>();

            EnsureEnhancedSwaggerProvider(services);

            services.TryAddTransient(s =>
                s.GetRequiredService<IOptions<SwaggerODataGeneratorOptions>>().Value
            );

            services.TryAddSingleton<EndpointDataSource>(sp =>
            {
                var compositeDataSource = sp.GetService<CompositeEndpointDataSource>();
                return compositeDataSource ?? new CompositeEndpointDataSource([]);
            });

            return services;
        }

        /// <summary>
        /// Adds enhanced Swagger support for OData with automatic OData query options documentation.
        /// </summary>
        /// <param name="services">The service collection.</param>
        /// <param name="odataSetupAction">Configuration for OData Swagger options.</param>
        /// <param name="queryOptionsSettings">Settings for OData query options documentation.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddEnhancedSwaggerGenODataWithQueryOptions(
            this IServiceCollection services,
            Action<SwaggerGenODataOptions>? odataSetupAction = null,
            ODataQueryOptionsSettings? queryOptionsSettings = null)
        {
            var resolvedQueryOptionsSettings = queryOptionsSettings ?? new ODataQueryOptionsSettings();

            services.AddEnhancedSwaggerGenOData(odataSetupAction);

            services.Configure<SwaggerGenODataOptions>(options => options.SwaggerGeneratorODataOptions.QueryOptionsSettings = resolvedQueryOptionsSettings);

            services.AddSwaggerGen(swaggerOptions => swaggerOptions.DocumentFilter<ODataQueryOptionsDocumentFilter>(resolvedQueryOptionsSettings));

            EnsureEnhancedSwaggerProvider(services);

            return services;
        }

        /// <summary>
        /// Configures SwaggerGen to use OData-specific document filters and operation filters.
        /// </summary>
        /// <param name="services">The service collection.</param>
        /// <param name="configureSwaggerGen">Additional SwaggerGen configuration.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddODataSwaggerGen(
            this IServiceCollection services,
            Action<SwaggerGenOptions>? configureSwaggerGen = null)
        {
            services.AddSwaggerGen(options =>
            {
                options.DocumentFilter<ODataQueryOptionsDocumentFilter>();
                configureSwaggerGen?.Invoke(options);
            });

            return services;
        }

        /// <summary>
        /// Adds Swagger support for OData and configures the pipeline with all OData features.
        /// </summary>
        /// <param name="services">The service collection.</param>
        /// <param name="configureOptions">Configuration for OData Swagger options.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddSwaggerGenForOData(
            this IServiceCollection services,
            Action<ODataSwaggerGenOptions>? configureOptions = null)
        {
            var options = new ODataSwaggerGenOptions();
            configureOptions?.Invoke(options);

            services.AddEnhancedSwaggerGenOData(opt =>
            {
                foreach (var doc in options.SwaggerDocs)
                {
                    opt.SwaggerDoc(doc.Key, doc.Value.Route, doc.Value.Info);
                }

                var generatorOptions = opt.SwaggerGeneratorODataOptions;
                generatorOptions.QueryOptionsSettings = options.QueryOptionsSettings;
                generatorOptions.EnableDocumentCaching = options.EnableDocumentCaching;
                generatorOptions.GenerateAdditionalODataPaths = options.GenerateAdditionalODataPaths;
                generatorOptions.MergeNonODataEndpoints = options.MergeNonODataEndpoints;
                generatorOptions.UseComponentQueryParameters = options.UseComponentQueryParameters;
                generatorOptions.ConfigureOpenApiConvertSettings = options.ConfigureOpenApiConvertSettings;

                foreach (var xmlPath in options.XmlDocumentationPaths)
                {
                    generatorOptions.XmlDocumentationPaths.Add(xmlPath);
                }
            });

            services.AddSwaggerGen(swaggerOptions =>
            {
                swaggerOptions.DocumentFilter<ODataQueryOptionsDocumentFilter>(options.QueryOptionsSettings);

                foreach (var xmlPath in options.XmlDocumentationPaths)
                {
                    if (File.Exists(xmlPath))
                    {
                        try
                        {
                            swaggerOptions.IncludeXmlComments(xmlPath);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
                        {
                            // Ignore malformed or unreadable XML files so document generation remains fail-safe.
                        }
                    }
                }

                options.ConfigureSwaggerGen?.Invoke(swaggerOptions);
            });

            EnsureEnhancedSwaggerProvider(services);

            return services;
        }

        private static void EnsureEnhancedSwaggerProvider(IServiceCollection services)
        {
            services.Replace(ServiceDescriptor.Transient<ISwaggerProvider, EnhancedSwaggerODataGenerator>());
            services.Replace(ServiceDescriptor.Transient<IAsyncSwaggerProvider, EnhancedSwaggerODataGenerator>());
        }
    }

    /// <summary>
    /// Configuration options for OData Swagger generation.
    /// </summary>
    public class ODataSwaggerGenOptions
    {
        /// <summary>
        /// Swagger documents to generate.
        /// </summary>
        internal Dictionary<string, (string Route, OpenApiInfo Info)> SwaggerDocs { get; } = [];

        /// <summary>
        /// XML documentation file paths to include.
        /// </summary>
        internal List<string> XmlDocumentationPaths { get; } = [];

        /// <summary>
        /// Gets or sets settings for OData query options.
        /// </summary>
        public ODataQueryOptionsSettings QueryOptionsSettings { get; set; } = new();

        /// <summary>
        /// Gets or sets a value indicating whether generated OpenAPI documents are cached. Default: true.
        /// </summary>
        public bool EnableDocumentCaching { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to synthesize additional OData property,
        /// raw value ($value), and navigation reference ($ref) paths. Default: false.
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

        /// <summary>
        /// Gets or sets additional SwaggerGen configuration.
        /// </summary>
        public Action<SwaggerGenOptions>? ConfigureSwaggerGen { get; set; }

        /// <summary>
        /// Adds a Swagger document for an OData route.
        /// </summary>
        /// <param name="name">Document name.</param>
        /// <param name="odataRoute">OData route prefix.</param>
        /// <param name="info">API info.</param>
        /// <returns>This options instance.</returns>
        public ODataSwaggerGenOptions AddDocument(string name, string odataRoute, OpenApiInfo info)
        {
            this.SwaggerDocs[name] = (odataRoute, info);
            return this;
        }

        /// <summary>
        /// Adds an XML documentation file to enrich generated operations with summary and remarks text.
        /// </summary>
        /// <param name="filePath">Path to the XML documentation file.</param>
        /// <returns>This options instance.</returns>
        public ODataSwaggerGenOptions IncludeXmlComments(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("XML documentation file path cannot be null or whitespace.", nameof(filePath));
            }

            this.XmlDocumentationPaths.Add(filePath);
            return this;
        }
    }
}

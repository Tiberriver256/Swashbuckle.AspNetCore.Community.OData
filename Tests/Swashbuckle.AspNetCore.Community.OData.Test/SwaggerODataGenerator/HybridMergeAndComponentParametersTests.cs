// -----------------------------------------------------------------------------
// <copyright file="HybridMergeAndComponentParametersTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.SwaggerODataGenerator
{
    [TestClass]
    public class HybridMergeAndComponentParametersTests
    {
        [TestMethod]
        public async Task GetSwagger_WithMergeNonODataEndpoints_MergesRestPathsSchemasAndAvoidsDuplicatingODataEndpoints()
        {
            var model = CreateShopModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");

            var odataEndpoint = CreateODataEndpoint(
                "odata",
                "/odata/Products",
                "GET",
                model,
                new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)));

            var odataApiDescription = CreateApiDescription(
                "GET",
                "odata/Products",
                typeof(HealthStatusDto),
                nameof(SampleRestController.GetHealth),
                endpointMetadata: [new TestRoutingMetadata("odata", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)))]);

            var healthApiDescription = CreateApiDescription(
                "GET",
                "api/health",
                typeof(HealthStatusDto),
                nameof(SampleRestController.GetHealth));

            var duplicateOpIdDescription = CreateApiDescription(
                "POST",
                "api/reports",
                typeof(ReportResultDto),
                nameof(SampleRestController.GenerateReport));

            var collidingPathDescription = CreateApiDescription(
                "GET",
                "Products",
                typeof(HealthStatusDto),
                nameof(SampleRestController.GetHealth));

            var apiDescriptionProvider = new StubApiDescriptionGroupCollectionProvider([
                odataApiDescription,
                healthApiDescription,
                duplicateOpIdDescription,
                collidingPathDescription
            ]);

            var asyncFilter = new CountingAsyncFilter();
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("HybridApp"));
            services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([odataEndpoint]));
            services.AddSingleton<IApiDescriptionGroupCollectionProvider>(apiDescriptionProvider);
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Hybrid API", Version = "v1" });
                opt.MergeNonODataEndpoints = true;
                opt.ConfigureSwaggerGen = s =>
                {
                    s.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                    {
                        Type = SecuritySchemeType.Http,
                        Scheme = "bearer"
                    });
                    s.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Bearer", doc)] = []
                    });
                    s.CustomOperationIds(desc => desc.RelativePath == "api/reports" ? "Products.Product.ListProduct" : desc.ActionDescriptor.RouteValues["action"]);
                    s.AddDocumentAsyncFilterInstance(asyncFilter);
                };
            });

            using var provider = services.BuildServiceProvider();

            var syncDoc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            Assert.Contains("/Products", syncDoc.Paths.Keys);
            Assert.Contains("/api/health", syncDoc.Paths.Keys);
            Assert.Contains("/api/reports", syncDoc.Paths.Keys);
            Assert.DoesNotContain("/odata/Products", syncDoc.Paths.Keys);
            Assert.IsNotNull(syncDoc.Components?.Schemas);
            Assert.IsTrue(syncDoc.Components.Schemas.ContainsKey(nameof(HealthStatusDto)));
            Assert.IsTrue(syncDoc.Components.Schemas.ContainsKey(nameof(ReportResultDto)));

            // OperationIds across merged OData + REST paths are unique.
            var allOpIds = syncDoc.Paths.Values
                .SelectMany(p => p.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
                .Select(o => o.OperationId)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToList();
            Assert.AreEqual(allOpIds.Count, allOpIds.Distinct(StringComparer.Ordinal).Count());

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(syncDoc);

            var asyncDoc = await provider.GetRequiredService<IAsyncSwaggerProvider>().GetSwaggerAsync("v1");
            Assert.Contains("/Products", asyncDoc.Paths.Keys);
            Assert.Contains("/api/health", asyncDoc.Paths.Keys);
            Assert.AreEqual(1, asyncFilter.InvocationCount);
            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(asyncDoc);
        }

        [TestMethod]
        public void GetSwagger_WithMergeNonODataEndpoints_WhenOnlyODataDescriptionsExist_SkipsMergeCleanly()
        {
            var model = CreateShopModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");

            var odataEndpoint = CreateODataEndpoint(
                "odata",
                "/odata/Products",
                "GET",
                model,
                new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)));

            var odataApiDescription = CreateApiDescription(
                "GET",
                "odata/Products",
                typeof(HealthStatusDto),
                nameof(SampleRestController.GetHealth),
                endpointMetadata: [new TestRoutingMetadata("odata", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)))]);

            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("OnlyOData"));
            services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([odataEndpoint]));
            services.AddSingleton<IApiDescriptionGroupCollectionProvider>(new StubApiDescriptionGroupCollectionProvider([odataApiDescription]));
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "OData Only", Version = "v1" });
                opt.MergeNonODataEndpoints = true;
            });

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            Assert.Contains("/Products", doc.Paths.Keys);
            Assert.DoesNotContain("/odata/Products", doc.Paths.Keys);
            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc);
        }

        [TestMethod]
        public void GetSwagger_WithUseComponentQueryParameters_DeduplicatesSharedParametersAndKeepsPerEndpointOverridesInline()
        {
            var model = CreateShopModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");
            var categoriesSet = model.EntityContainer.FindEntitySet("Categories");

            var endpoints = new List<Endpoint>
            {
                CreateODataEndpoint(
                    "odata",
                    "/odata/Products",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)),
                    new EnableQueryAttribute { MaxTop = 25 }),
                CreateODataEndpoint(
                    "odata",
                    "/odata/Categories",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(categoriesSet)))
            };

            // Case 1: With DeriveExamplesFromEdm = false, all shared query params become component $refs,
            // except /Products $top which has a custom MaxTop = 25 override.
            var services1 = new ServiceCollection();
            services1.AddSingleton<EndpointDataSource>(new TestEndpointDataSource(endpoints));
            services1.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services1.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Component Params", Version = "v1" });
                opt.UseComponentQueryParameters = true;
                opt.QueryOptionsSettings.DeriveExamplesFromEdm = false;
                opt.QueryOptionsSettings.EnableSearch = true;
            });

            using (var provider1 = services1.BuildServiceProvider())
            {
                var doc1 = provider1.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

                Assert.IsNotNull(doc1.Components?.Parameters);
                foreach (var key in new[]
                {
                    "odata-filter",
                    "odata-select",
                    "odata-expand",
                    "odata-orderby",
                    "odata-top",
                    "odata-skip",
                    "odata-count",
                    "odata-search",
                    "odata-format"
                })
                {
                    Assert.IsTrue(doc1.Components.Parameters.ContainsKey(key), $"Expected component parameter '{key}'.");
                }

                var categoriesParams = GetRequiredGetParameters(doc1, "/Categories");
                Assert.IsInstanceOfType<OpenApiParameterReference>(categoriesParams.Single(p => p.Name == "$top"));
                Assert.IsInstanceOfType<OpenApiParameterReference>(categoriesParams.Single(p => p.Name == "$filter"));
                Assert.IsInstanceOfType<OpenApiParameterReference>(categoriesParams.Single(p => p.Name == "$skip"));

                var productsParams = GetRequiredGetParameters(doc1, "/Products");
                var overriddenTop = productsParams.Single(p => p.Name == "$top");
                Assert.IsInstanceOfType<OpenApiParameter>(overriddenTop);
                Assert.IsNotNull(overriddenTop.Schema);
                Assert.AreEqual("25", overriddenTop.Schema.Maximum);
                Assert.IsInstanceOfType<OpenApiParameterReference>(productsParams.Single(p => p.Name == "$skip"));

                EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc1);
            }

            // Case 2: With DeriveExamplesFromEdm = true, entity-specific descriptions stay inline while
            // shared params ($skip, $count, $format, and un-overridden $top) use component references.
            var services2 = new ServiceCollection();
            services2.AddSingleton<EndpointDataSource>(new TestEndpointDataSource(endpoints));
            services2.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services2.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Mixed Params", Version = "v1" });
                opt.UseComponentQueryParameters = true;
            });

            using var provider2 = services2.BuildServiceProvider();
            var doc2 = provider2.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            var mixedProductsParams = GetRequiredGetParameters(doc2, "/Products");
            var derivedSelect = mixedProductsParams.Single(p => p.Name == "$select");
            Assert.IsInstanceOfType<OpenApiParameter>(derivedSelect);
            Assert.IsNotNull(derivedSelect.Description);
            Assert.Contains("Id,Name,Price", derivedSelect.Description);
            Assert.IsInstanceOfType<OpenApiParameterReference>(mixedProductsParams.Single(p => p.Name == "$skip"));
            Assert.IsInstanceOfType<OpenApiParameterReference>(mixedProductsParams.Single(p => p.Name == "$count"));
            Assert.IsInstanceOfType<OpenApiParameterReference>(mixedProductsParams.Single(p => p.Name == "$format"));

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc2);
        }

        private static IList<IOpenApiParameter> GetRequiredGetParameters(OpenApiDocument doc, string path)
        {
            Assert.IsTrue(doc.Paths.TryGetValue(path, out var pathItem));
            Assert.IsNotNull(pathItem?.Operations);
            Assert.IsTrue(pathItem.Operations.TryGetValue(HttpMethod.Get, out var getOp));
            Assert.IsNotNull(getOp?.Parameters);
            return getOp.Parameters;
        }

        private static IEdmModel CreateShopModel()
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<ShopProduct>("Products");
            builder.EntitySet<ShopCategory>("Categories");
            return builder.GetEdmModel();
        }

        private static ApiDescription CreateApiDescription(
            string httpMethod,
            string relativePath,
            Type responseType,
            string methodName,
            IList<object>? endpointMetadata = null)
        {
            var methodInfo = typeof(SampleRestController).GetMethod(methodName);
            Assert.IsNotNull(methodInfo);
            var descriptor = new ControllerActionDescriptor
            {
                ControllerName = "SampleRest",
                ActionName = methodName,
                ControllerTypeInfo = typeof(SampleRestController).GetTypeInfo(),
                MethodInfo = methodInfo,
                RouteValues = new Dictionary<string, string?>
                {
                    ["controller"] = "SampleRest",
                    ["action"] = methodName
                },
                EndpointMetadata = endpointMetadata ?? []
            };

            var description = new ApiDescription
            {
                HttpMethod = httpMethod,
                RelativePath = relativePath,
                ActionDescriptor = descriptor
            };

            var metadataProvider = new EmptyModelMetadataProvider();
            description.SupportedResponseTypes.Add(new ApiResponseType
            {
                StatusCode = StatusCodes.Status200OK,
                Type = responseType,
                ModelMetadata = metadataProvider.GetMetadataForType(responseType),
                ApiResponseFormats =
                [
                    new ApiResponseFormat { MediaType = "application/json" }
                ]
            });

            return description;
        }

        private static RouteEndpoint CreateODataEndpoint(
            string prefix,
            string rawText,
            string httpMethod,
            IEdmModel model,
            ODataPathTemplate template,
            params object[] extraMetadata)
        {
            var allMetadata = new List<object>
            {
                new HttpMethodMetadata([httpMethod]),
                new TestRoutingMetadata(prefix, model, template)
            };
            allMetadata.AddRange(extraMetadata);

            return new RouteEndpoint(
                _ => Task.CompletedTask,
                RoutePatternFactory.Parse(rawText),
                0,
                new EndpointMetadataCollection(allMetadata),
                rawText);
        }

        private sealed class SampleRestController
        {
            public static HealthStatusDto GetHealth() => new();

            public static ReportResultDto GenerateReport() => new();
        }

        private sealed class ShopProduct
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public decimal Price { get; set; }
        }

        private sealed class ShopCategory
        {
            public int Id { get; set; }
            public string Title { get; set; } = string.Empty;
        }

        private sealed class HealthStatusDto
        {
            public string Status { get; set; } = "Healthy";
        }

        private sealed class ReportResultDto
        {
            public Guid ReportId { get; set; }
        }

        private sealed class CountingAsyncFilter : IDocumentAsyncFilter
        {
            public int InvocationCount { get; private set; }

            public Task ApplyAsync(OpenApiDocument swaggerDoc, DocumentFilterContext context, CancellationToken cancellationToken)
            {
                _ = swaggerDoc;
                _ = context;
                _ = cancellationToken;
                this.InvocationCount++;
                return Task.CompletedTask;
            }
        }

        private sealed class StubApiDescriptionGroupCollectionProvider(IReadOnlyList<ApiDescription> items) : IApiDescriptionGroupCollectionProvider
        {
            public ApiDescriptionGroupCollection ApiDescriptionGroups { get; } =
                new([new ApiDescriptionGroup("default", items)], 1);
        }

        private sealed class TestEndpointDataSource(IReadOnlyList<Endpoint> endpoints) : EndpointDataSource
        {
            public override IReadOnlyList<Endpoint> Endpoints { get; } = endpoints;
            public override IChangeToken GetChangeToken() => NullChangeToken.Instance;
        }

        private sealed class NullChangeToken : IChangeToken
        {
            public static readonly NullChangeToken Instance = new();
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => NullDisposable.Instance;
        }

        private sealed class NullDisposable : IDisposable
        {
            public static readonly NullDisposable Instance = new();
            public void Dispose() { }
        }

        private sealed class TestRoutingMetadata(string prefix, IEdmModel model, ODataPathTemplate template) : IODataRoutingMetadata
        {
            public string Prefix { get; } = prefix;
            public IEdmModel Model { get; } = model;
            public ODataPathTemplate Template { get; } = template;
            public bool IsConventional => true;
        }

        private sealed class TestWebHostEnvironment(string applicationName) : IWebHostEnvironment
        {
            public string ApplicationName { get; set; } = applicationName;
            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
            public string WebRootPath { get; set; } = string.Empty;
            public string EnvironmentName { get; set; } = "Development";
            public string ContentRootPath { get; set; } = string.Empty;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}

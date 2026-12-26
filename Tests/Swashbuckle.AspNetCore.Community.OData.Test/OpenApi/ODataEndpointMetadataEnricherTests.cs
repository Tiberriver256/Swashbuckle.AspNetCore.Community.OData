// -----------------------------------------------------------------------------
// <copyright file="ODataEndpointMetadataEnricherTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Community.OData.Tests.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Swagger;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.OpenApi
{
    [TestClass]
    public class ODataEndpointMetadataEnricherTests
    {
        [TestMethod]
        public void GetSwagger_AppliesSecuritySchemesAuthorizeAllowAnonymousObsoleteTagsProducesAndXmlDocs()
        {
            var model = CreateCatalogModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");
            var categoriesSet = model.EntityContainer.FindEntitySet("Categories");
            var productKeyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, productsSet.EntityType, productsSet);

            var getProductsMethod = GetRequiredMethod(typeof(SampleCatalogController), nameof(SampleCatalogController.GetProducts));
            var getProductMethod = GetRequiredMethod(typeof(SampleCatalogController), nameof(SampleCatalogController.GetProduct));
#pragma warning disable CS0618
            var getCategoriesMethod = GetRequiredMethod(typeof(LegacyCategoriesController), nameof(LegacyCategoriesController.GetCategories));
#pragma warning restore CS0618

            var endpoints = new List<Endpoint>
            {
                CreateEndpoint(
                    "odata",
                    "/odata/Products",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)),
                    new AuthorizeAttribute(),
                    new TagsAttribute("Catalog", "Public"),
                    new ProducesResponseTypeAttribute(StatusCodes.Status404NotFound),
                    new ProducesResponseTypeAttribute(StatusCodes.Status409Conflict),
                    new EnableQueryAttribute { AllowedQueryOptions = AllowedQueryOptions.Filter | AllowedQueryOptions.Top, MaxTop = 25, PageSize = 10 },
                    CreateActionDescriptor(typeof(SampleCatalogController), getProductsMethod)),
                CreateEndpoint(
                    "odata",
                    "/odata/Products({key})",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), productKeyTemplate),
                    new AuthorizeAttribute(),
                    new AllowAnonymousAttribute(),
                    new ProducesResponseTypeAttribute(StatusCodes.Status404NotFound),
                    CreateActionDescriptor(typeof(SampleCatalogController), getProductMethod)),
                CreateEndpoint(
                    "odata",
                    "/odata/Categories",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(categoriesSet)),
#pragma warning disable CS0618
                    CreateActionDescriptor(typeof(LegacyCategoriesController), getCategoriesMethod))
#pragma warning restore CS0618
            };

            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("CatalogApi"));
            services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource(endpoints));
            services.Configure<ODataOptions>(opt =>
            {
                opt.AddRouteComponents("odata", model);
                opt.EnableQueryFeatures(50);
            });

            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Catalog API", Version = "v1" });
                opt.ConfigureSwaggerGen = s =>
                {
                    s.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                    {
                        Type = SecuritySchemeType.Http,
                        Scheme = "bearer",
                        BearerFormat = "JWT",
                        Description = "JWT bearer authentication"
                    });
                    s.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Bearer", doc)] = []
                    });
                };
            });

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            // Security scheme and document-level requirement bridged from SwaggerGenOptions.
            Assert.IsNotNull(doc.Components?.SecuritySchemes);
            Assert.IsTrue(doc.Components.SecuritySchemes.ContainsKey("Bearer"));
            Assert.IsNotNull(doc.Security);
            Assert.HasCount(1, doc.Security);

            // /Products GET: [Authorize], [Tags], [ProducesResponseType], [EnableQuery], auto-discovered XML docs.
            var productsGet = GetRequiredOperation(doc, "/Products", HttpMethod.Get);
            Assert.IsNotNull(productsGet.Security);
            Assert.HasCount(1, productsGet.Security);
            var productResponses = GetRequiredResponses(productsGet);
            Assert.IsTrue(productResponses.ContainsKey("401"));
            Assert.IsTrue(productResponses.ContainsKey("403"));
            Assert.IsTrue(productResponses.ContainsKey("404"));
            Assert.IsTrue(productResponses.ContainsKey("409"));
            Assert.AreEqual("Not Found", productResponses["404"].Description);
            Assert.AreEqual("Conflict", productResponses["409"].Description);

            Assert.IsNotNull(productsGet.Tags);
            var productTagNames = productsGet.Tags.Select(t => t.Name).ToList();
            Assert.Contains("Catalog", productTagNames);
            Assert.Contains("Public", productTagNames);
            Assert.IsNotNull(doc.Tags);
            Assert.Contains(t => t.Name == "Catalog", doc.Tags);

            Assert.AreEqual("Lists all catalog products.", productsGet.Summary);
            Assert.AreEqual("Supports filtering by Name and paging.", productsGet.Description);

            // Per-endpoint [EnableQuery] respected (only $filter and $top, MaxTop=25, PageSize=10).
            var productParams = GetRequiredParameters(productsGet);
            Assert.Contains(p => p.Name == "$filter", productParams);
            Assert.Contains(p => p.Name == "$top", productParams);
            Assert.DoesNotContain(p => p.Name == "$select", productParams);
            Assert.DoesNotContain(p => p.Name == "$skip", productParams);
            var topParam = productParams.Single(p => p.Name == "$top");
            Assert.IsNotNull(topParam.Schema);
            Assert.AreEqual("25", topParam.Schema.Maximum);
            Assert.IsNotNull(topParam.Description);
            Assert.Contains("Server page size: 10.", topParam.Description);

            // /Products({key}) GET: [AllowAnonymous] overrides [Authorize]; XML doc + [Obsolete] on method.
            var productByKeyGet = GetRequiredOperation(doc, "/Products({key})", HttpMethod.Get);
            Assert.IsTrue(productByKeyGet.Security == null || productByKeyGet.Security.Count == 0);
            var keyResponses = GetRequiredResponses(productByKeyGet);
            Assert.IsFalse(keyResponses.ContainsKey("401"));
            Assert.IsFalse(keyResponses.ContainsKey("403"));
            Assert.IsTrue(keyResponses.ContainsKey("404"));
            Assert.IsTrue(productByKeyGet.Deprecated);
            Assert.AreEqual("Gets a single product by key.", productByKeyGet.Summary);

            // /Categories GET: controller-level [Obsolete] + global EnableQueryFeatures(50) cap.
            var categoriesGet = GetRequiredOperation(doc, "/Categories", HttpMethod.Get);
            Assert.IsTrue(categoriesGet.Deprecated);
            var catTopParam = GetRequiredParameters(categoriesGet).Single(p => p.Name == "$top");
            Assert.IsNotNull(catTopParam.Schema);
            Assert.AreEqual("50", catTopParam.Schema.Maximum);
            Assert.IsNotNull(catTopParam.Description);
            Assert.DoesNotContain("Server page size", catTopParam.Description);

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc);
        }

        [TestMethod]
        public void GetSwagger_ControllerLevelEnableQueryCapsMaxTopAndOmitsPageSizeWhenMaxTopIsLower()
        {
            var model = CreateCatalogModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");
            var method = GetRequiredMethod(typeof(CappedProductsController), nameof(CappedProductsController.GetProducts));

            var endpoints = new List<Endpoint>
            {
                CreateEndpoint(
                    "odata",
                    "/odata/Products",
                    "GET",
                    model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)),
                    CreateActionDescriptor(typeof(CappedProductsController), method))
            };

            var services = new ServiceCollection();
            services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource(endpoints));
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Capped API", Version = "v1" });
                opt.QueryOptionsSettings.MaxTop = 40;
            });

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            var productsGet = GetRequiredOperation(doc, "/Products", HttpMethod.Get);
            var productParams = GetRequiredParameters(productsGet);
            var topParam = productParams.Single(p => p.Name == "$top");
            Assert.IsNotNull(topParam.Schema);
            Assert.AreEqual("40", topParam.Schema.Maximum);
            Assert.IsNotNull(topParam.Description);
            Assert.DoesNotContain("Server page size", topParam.Description);
            Assert.Contains(p => p.Name == "$filter", productParams);
            Assert.DoesNotContain(p => p.Name == "$expand", productParams);
            Assert.IsTrue(GetRequiredResponses(productsGet).ContainsKey("400"));

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc);
        }

        [TestMethod]
        public void GetSwagger_ExplicitXmlCommentsFile_OverridesSummaryAndRemarksAndHandlesMalformedFilesSafely()
        {
            var model = CreateCatalogModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");
            var getProductsMethod = GetRequiredMethod(typeof(SampleCatalogController), nameof(SampleCatalogController.GetProducts));
            var fullTypeName = typeof(SampleCatalogController).FullName;
            Assert.IsNotNull(fullTypeName);
            var memberId = $"M:{fullTypeName.Replace('+', '.')}.{nameof(SampleCatalogController.GetProducts)}";

            var tempXmlPath = Path.Combine(Path.GetTempPath(), $"odata-xmldoc-{Guid.NewGuid():N}.xml");
            var brokenXmlPath = Path.Combine(Path.GetTempPath(), $"odata-broken-{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(
                    tempXmlPath,
                    $"""
                    <?xml version="1.0"?>
                    <doc>
                      <members>
                        <member name="{memberId}">
                          <summary>Explicit summary for <see cref="T:Shop.Product"/> items.</summary>
                          <remarks>Uses <paramref name="filter"/> safely.</remarks>
                        </member>
                      </members>
                    </doc>
                    """);
                File.WriteAllText(brokenXmlPath, "<doc><unclosed>");

                var endpoints = new List<Endpoint>
                {
                    CreateEndpoint(
                        "odata",
                        "/odata/Products",
                        "GET",
                        model,
                        new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)),
                        CreateActionDescriptor(typeof(SampleCatalogController), getProductsMethod))
                };

                var services = new ServiceCollection();
                services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource(endpoints));
                services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
                services.AddSwaggerGenForOData(opt =>
                {
                    opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "XML API", Version = "v1" })
                        .IncludeXmlComments(brokenXmlPath)
                        .IncludeXmlComments(tempXmlPath);
                    opt.ConfigureSwaggerGen = s =>
                        s.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
                        {
                            Type = SecuritySchemeType.ApiKey,
                            In = ParameterLocation.Header,
                            Name = "X-Api-Key"
                        });
                });

                using var provider = services.BuildServiceProvider();
                var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

                // Minimal DI container (no IWebHostEnvironment) still bridges SecuritySchemes.
                Assert.IsNotNull(doc.Components?.SecuritySchemes);
                Assert.IsTrue(doc.Components.SecuritySchemes.ContainsKey("ApiKey"));

                var productsGet = GetRequiredOperation(doc, "/Products", HttpMethod.Get);
                Assert.AreEqual("Explicit summary for Product items.", productsGet.Summary);
                Assert.AreEqual("Uses filter safely.", productsGet.Description);

                EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc);
            }
            finally
            {
                if (File.Exists(tempXmlPath))
                {
                    File.Delete(tempXmlPath);
                }

                if (File.Exists(brokenXmlPath))
                {
                    File.Delete(brokenXmlPath);
                }
            }
        }

        [TestMethod]
        public void GetSwagger_LogsActionableWarningWhenZeroODataPathsMatchConfiguredPrefix()
        {
            var model = CreateCatalogModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products");

            // Case 1: Mismatched prefix -> warns with discovered prefixes.
            var logger1 = new CapturingLogger<EnhancedSwaggerODataGenerator>();
            var services1 = new ServiceCollection();
            services1.AddSingleton<ILogger<EnhancedSwaggerODataGenerator>>(logger1);
            services1.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([
                CreateEndpoint("v2", "/v2/Products", "GET", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)))
            ]));
            services1.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services1.AddEnhancedSwaggerGenOData(opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Mismatch", Version = "v1" }));

            using (var sp1 = services1.BuildServiceProvider())
            {
                _ = sp1.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            }

            Assert.ContainsSingle(e => e.Level == LogLevel.Warning, logger1.Entries);
            var warning1 = logger1.Entries.Single(e => e.Level == LogLevel.Warning).Message;
            Assert.Contains("v1", warning1);
            Assert.Contains("odata", warning1);
            Assert.Contains("v2", warning1);

            // Case 2: No OData endpoints at all -> advises checking MapControllers / AddRouteComponents.
            var logger2 = new CapturingLogger<EnhancedSwaggerODataGenerator>();
            var services2 = new ServiceCollection();
            services2.AddSingleton<ILogger<EnhancedSwaggerODataGenerator>>(logger2);
            services2.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([]));
            services2.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services2.AddEnhancedSwaggerGenOData(opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Empty", Version = "v1" }));

            using (var sp2 = services2.BuildServiceProvider())
            {
                _ = sp2.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            }

            Assert.ContainsSingle(e => e.Level == LogLevel.Warning, logger2.Entries);
            var warning2 = logger2.Entries.Single(e => e.Level == LogLevel.Warning).Message;
            Assert.Contains("MapControllers", warning2);
            Assert.Contains("AddRouteComponents", warning2);
        }

        private static MethodInfo GetRequiredMethod(Type type, string methodName)
        {
            var method = type.GetMethod(methodName);
            Assert.IsNotNull(method);
            return method;
        }

        private static OpenApiOperation GetRequiredOperation(OpenApiDocument doc, string path, HttpMethod method)
        {
            Assert.IsTrue(doc.Paths.TryGetValue(path, out var pathItem));
            Assert.IsNotNull(pathItem?.Operations);
            Assert.IsTrue(pathItem.Operations.TryGetValue(method, out var operation));
            Assert.IsNotNull(operation);
            return operation;
        }

        private static OpenApiResponses GetRequiredResponses(OpenApiOperation operation)
        {
            Assert.IsNotNull(operation.Responses);
            return operation.Responses;
        }

        private static IList<IOpenApiParameter> GetRequiredParameters(OpenApiOperation operation)
        {
            Assert.IsNotNull(operation.Parameters);
            return operation.Parameters;
        }

        private static IEdmModel CreateCatalogModel()
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<CatalogProduct>("Products");
            builder.EntitySet<CatalogCategory>("Categories");
            return builder.GetEdmModel();
        }

        private static ControllerActionDescriptor CreateActionDescriptor(Type controllerType, MethodInfo method) => new()
        {
            ControllerTypeInfo = controllerType.GetTypeInfo(),
            MethodInfo = method,
            ControllerName = controllerType.Name,
            ActionName = method.Name
        };

        private static RouteEndpoint CreateEndpoint(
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

        private sealed class CatalogProduct
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public decimal Price { get; set; }
        }

        private sealed class CatalogCategory
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
        }

        /// <summary>
        /// Sample controller whose XML comments are auto-discovered from the compiled test assembly XML.
        /// </summary>
        internal sealed class SampleCatalogController
        {
            /// <summary>
            /// Lists all catalog products.
            /// </summary>
            /// <remarks>
            /// Supports filtering by <see cref="CatalogProduct.Name"/> and paging.
            /// </remarks>
            public static IActionResult GetProducts() => new OkResult();

            /// <summary>
            /// Gets a single product by key.
            /// </summary>
            /// <param name="key">Product key.</param>
            [Obsolete("Use v2 endpoint instead.")]
            public static IActionResult GetProduct(int key)
            {
                _ = key;
                return new OkResult();
            }
        }

        /// <summary>
        /// Obsolete controller verifying controller-level deprecation.
        /// </summary>
        [Obsolete("Replaced by v2 categories.")]
        internal sealed class LegacyCategoriesController
        {
            /// <summary>
            /// Lists legacy categories.
            /// </summary>
            public static IActionResult GetCategories() => new OkResult();
        }

        /// <summary>
        /// Controller with controller-level EnableQuery and method-level ProducesResponseType.
        /// </summary>
        [EnableQuery(AllowedQueryOptions = AllowedQueryOptions.Filter | AllowedQueryOptions.Top, MaxTop = 200, PageSize = 100)]
        internal sealed class CappedProductsController
        {
            /// <summary>
            /// Gets products with controller-level query cap.
            /// </summary>
            [ProducesResponseType(StatusCodes.Status400BadRequest)]
            public static IActionResult GetProducts(List<string> tags, string[] filters)
            {
                _ = tags;
                _ = filters;
                return new OkResult();
            }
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

        private sealed class CapturingLogger<T> : ILogger<T>
        {
            public List<(LogLevel Level, string Message)> Entries { get; } = [];

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                this.Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}

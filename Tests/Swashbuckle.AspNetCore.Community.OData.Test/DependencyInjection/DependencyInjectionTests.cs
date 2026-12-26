// -----------------------------------------------------------------------------
// <copyright file="DependencyInjectionTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Swagger;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.DependencyInjection
{
    [TestClass]
    public class DependencyInjectionTests
    {
        [TestMethod]
        public void ConfigureOptions_DeepCopiesQuerySettingsAndOpenApiInfo()
        {
            var source = new SwaggerGenODataOptions();
            source.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Original", Version = "1.0" });
            source.SwaggerGeneratorODataOptions.QueryOptionsSettings = new ODataQueryOptionsSettings
            {
                MaxTop = 42,
                EnableSearch = true
            };
            source.SwaggerGeneratorODataOptions.EnableDocumentCaching = false;
            source.SwaggerGeneratorODataOptions.GenerateAdditionalODataPaths = true;
            source.SwaggerGeneratorODataOptions.MergeNonODataEndpoints = true;
            source.SwaggerGeneratorODataOptions.UseComponentQueryParameters = true;
            source.IncludeXmlComments("docs/api.xml");

            var configurator = new ConfigureSwaggerODataGeneratorOptions(
                Options.Create(source),
                Options.Create(new ODataOptions()));

            var first = new SwaggerODataGeneratorOptions();
            var second = new SwaggerODataGeneratorOptions();
            configurator.Configure(first);
            configurator.Configure(second);

            first.QueryOptionsSettings.MaxTop = 999;
            first.SwaggerDocs["v1"].ApiInfo.Title = "Mutated";
            first.XmlDocumentationPaths.Add("docs/mutated.xml");

            Assert.AreEqual(42, second.QueryOptionsSettings.MaxTop);
            Assert.AreEqual(42, source.SwaggerGeneratorODataOptions.QueryOptionsSettings.MaxTop);
            Assert.AreEqual("Original", second.SwaggerDocs["v1"].ApiInfo.Title);
            Assert.AreEqual("Original", source.SwaggerGeneratorODataOptions.SwaggerDocs["v1"].ApiInfo.Title);
            Assert.IsFalse(second.EnableDocumentCaching);
            Assert.IsTrue(second.GenerateAdditionalODataPaths);
            Assert.IsTrue(second.MergeNonODataEndpoints);
            Assert.IsTrue(second.UseComponentQueryParameters);
            Assert.HasCount(1, second.XmlDocumentationPaths);
            Assert.AreEqual("docs/api.xml", second.XmlDocumentationPaths[0]);
        }

        [TestMethod]
        public void ConfigureOptions_MergesRouteComponentsAlongsideManualEdmModels()
        {
            var manualModel = CreateModel("ManualItems");
            var routeModel = CreateModel("RouteItems");
            var overriddenModel = CreateModel("OverriddenItems");

            var source = new SwaggerGenODataOptions();
            source.SwaggerGeneratorODataOptions.EdmModels["manual"] = manualModel;
            source.SwaggerGeneratorODataOptions.EdmModels["shared"] = manualModel;

            var odataOptions = new ODataOptions();
            odataOptions.AddRouteComponents("odata", routeModel);
            odataOptions.AddRouteComponents("shared", overriddenModel);

            var configurator = new ConfigureSwaggerODataGeneratorOptions(
                Options.Create(source),
                Options.Create(odataOptions));

            var target = new SwaggerODataGeneratorOptions();
            configurator.Configure(target);

            Assert.HasCount(3, target.EdmModels);
            Assert.AreSame(manualModel, target.EdmModels["manual"]);
            Assert.AreSame(routeModel, target.EdmModels["odata"]);
            Assert.AreSame(manualModel, target.EdmModels["shared"]);
        }

        [TestMethod]
        public void SwaggerDocExtension_IsIdempotentOnReRegistration()
        {
            var options = new SwaggerGenODataOptions();
            options.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "First", Version = "1.0" });
            options.SwaggerDoc("v1", "v1", new OpenApiInfo { Title = "Second", Version = "2.0" });

            Assert.HasCount(1, options.SwaggerGeneratorODataOptions.SwaggerDocs);
            Assert.AreEqual("v1", options.SwaggerGeneratorODataOptions.SwaggerDocs["v1"].OdataRoute);
            Assert.AreEqual("Second", options.SwaggerGeneratorODataOptions.SwaggerDocs["v1"].ApiInfo.Title);
        }

        [TestMethod]
        public void ServiceCollectionExtensions_WireEnhancedSwaggerProviderAndSingletonCache()
        {
            var model = CreateModel("Products");
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddSingleton<EndpointDataSource>(CreateEndpointDataSource("odata", "Products", model));
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Products API", Version = "v1" });
                opt.QueryOptionsSettings.EnableSearch = true;
            });

            using var provider = services.BuildServiceProvider();
            var swaggerProvider = provider.GetRequiredService<ISwaggerProvider>();
            var asyncProvider = provider.GetRequiredService<IAsyncSwaggerProvider>();

            Assert.IsInstanceOfType<EnhancedSwaggerODataGenerator>(swaggerProvider);
            Assert.IsInstanceOfType<EnhancedSwaggerODataGenerator>(asyncProvider);

            var doc1 = swaggerProvider.GetSwagger("v1");
            var doc2 = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            Assert.AreSame(doc1, doc2);
            Assert.Contains("/Products", doc1.Paths.Keys);
        }

        [TestMethod]
        public void AddEnhancedSwaggerGenODataWithQueryOptions_RegistersProviderAndAppliesSettings()
        {
            var model = CreateModel("Products");
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddSingleton<EndpointDataSource>(CreateEndpointDataSource("odata", "Products", model));
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddEnhancedSwaggerGenODataWithQueryOptions(
                opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Query API", Version = "v1" }),
                new ODataQueryOptionsSettings { EnableSearch = true, MaxTop = 25, DefaultTop = 10 });

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            var getOp = doc.Paths["/Products"].Operations![System.Net.Http.HttpMethod.Get];
            Assert.Contains(p => p.Name == "$search", getOp.Parameters!);
            Assert.Contains(p => p.Name == "$format", getOp.Parameters!);
        }

        [TestMethod]
        public void AddODataSwaggerGen_AndLegacyExtensionShims_RegisterServices()
        {
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddODataSwaggerGen(opt => opt.SwaggerDoc("v1", new OpenApiInfo { Title = "OData", Version = "v1" }));

            var legacyServices = new ServiceCollection();
            var model = CreateModel("Products");
            legacyServices.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
#pragma warning disable CS0618
            legacyServices.AddSwaggerGenOData(opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Legacy", Version = "v1" }));
            legacyServices.ConfigureSwaggerODataGen(opt => opt.SwaggerGeneratorODataOptions.EnableDocumentCaching = false);
#pragma warning restore CS0618

            using var provider = legacyServices.BuildServiceProvider();
            Assert.IsInstanceOfType<EnhancedSwaggerODataGenerator>(provider.GetRequiredService<ISwaggerProvider>());
        }

        [TestMethod]
        public void ZeroConfig_AutoDiscoversSingleAndMultipleODataRoutes()
        {
            var singleModel = CreateModel("Products");
            var singleServices = new ServiceCollection();
            singleServices.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("CatalogApp"));
            singleServices.AddSingleton<EndpointDataSource>(CreateEndpointDataSource("odata", "Products", singleModel));
            singleServices.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", singleModel));
            singleServices.AddSwaggerGenForOData();

            using (var singleProvider = singleServices.BuildServiceProvider())
            {
                var doc = singleProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
                Assert.AreEqual("CatalogApp", doc.Info.Title);
                Assert.AreEqual("v1", doc.Info.Version);
                Assert.Contains("/Products", doc.Paths.Keys);
            }

            var noEnvServices = new ServiceCollection();
            noEnvServices.AddSingleton<EndpointDataSource>(CreateEndpointDataSource("odata", "Products", singleModel));
            noEnvServices.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", singleModel));
            noEnvServices.AddSwaggerGenForOData();

            using (var noEnvProvider = noEnvServices.BuildServiceProvider())
            {
                var doc = noEnvProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
                Assert.AreEqual("OData API", doc.Info.Title);
                Assert.Contains("/Products", doc.Paths.Keys);
            }

            var v2Model = CreateModel("Orders");
            var rootModel = CreateModel("HealthItems");
            var multiServices = new ServiceCollection();
            multiServices.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("MultiApp"));
            multiServices.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([
                CreateEntitySetEndpoint("odata", "Products", singleModel),
                CreateEntitySetEndpoint("v2", "Orders", v2Model),
                CreateEntitySetEndpoint(string.Empty, "HealthItems", rootModel)
            ]));
            multiServices.Configure<ODataOptions>(opt =>
            {
                opt.AddRouteComponents("odata", singleModel);
                opt.AddRouteComponents("v2", v2Model);
                opt.AddRouteComponents(string.Empty, rootModel);
            });
            multiServices.AddSwaggerGenForOData();

            using var multiProvider = multiServices.BuildServiceProvider();
            var swaggerProvider = multiProvider.GetRequiredService<ISwaggerProvider>();
            var odataDoc = swaggerProvider.GetSwagger("odata");
            var v2Doc = swaggerProvider.GetSwagger("v2");
            var rootDoc = swaggerProvider.GetSwagger("v1");

            Assert.Contains("/Products", odataDoc.Paths.Keys);
            Assert.Contains("/Orders", v2Doc.Paths.Keys);
            Assert.Contains("/HealthItems", rootDoc.Paths.Keys);
            Assert.AreEqual("MultiApp", rootDoc.Info.Title);
            Assert.AreEqual("MultiApp (v2)", v2Doc.Info.Title);
        }

        [TestMethod]
        public void AddSwaggerGenForOData_WiresAllUnifiedFluentOptions()
        {
            var model = CreateModel("Products");
            var entitySet = model.EntityContainer.FindEntitySet("Products");
            var keyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, entitySet.EntityType, entitySet);
            var keyEndpoint = new RouteEndpoint(
                _ => Task.CompletedTask,
                RoutePatternFactory.Parse("/odata/Products({key})"),
                0,
                new EndpointMetadataCollection(
                    new HttpMethodMetadata(["GET"]),
                    new TestRoutingMetadata("odata", model, new ODataPathTemplate(new EntitySetSegmentTemplate(entitySet), keyTemplate))),
                "/odata/Products({key})");

            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("FluentApp"));
            services.AddSingleton<EndpointDataSource>(new TestEndpointDataSource([
                CreateEntitySetEndpoint("odata", "Products", model),
                keyEndpoint
            ]));
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));

            var convertCallbackCalled = false;
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Fluent", Version = "v1" })
                    .IncludeXmlComments("missing-optional.xml");
                opt.EnableDocumentCaching = false;
                opt.GenerateAdditionalODataPaths = true;
                opt.MergeNonODataEndpoints = true;
                opt.UseComponentQueryParameters = true;
                opt.ConfigureOpenApiConvertSettings = _ => convertCallbackCalled = true;
            });

            using var provider = services.BuildServiceProvider();
            var resolved = provider.GetRequiredService<SwaggerODataGeneratorOptions>();

            Assert.IsFalse(resolved.EnableDocumentCaching);
            Assert.IsTrue(resolved.GenerateAdditionalODataPaths);
            Assert.IsTrue(resolved.MergeNonODataEndpoints);
            Assert.IsTrue(resolved.UseComponentQueryParameters);
            Assert.HasCount(1, resolved.XmlDocumentationPaths);
            Assert.AreEqual("missing-optional.xml", resolved.XmlDocumentationPaths[0]);

            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            Assert.IsTrue(convertCallbackCalled);
            Assert.Contains("/Products({key})/Name", doc.Paths.Keys);

            Assert.Throws<ArgumentException>(() => new ODataSwaggerGenOptions().IncludeXmlComments(" "));
            Assert.Throws<ArgumentException>(() => new SwaggerGenODataOptions().IncludeXmlComments(string.Empty));
        }

        private static RouteEndpoint CreateEntitySetEndpoint(string prefix, string entitySetName, IEdmModel model)
        {
            var entitySet = model.EntityContainer.FindEntitySet(entitySetName);
            var raw = string.IsNullOrEmpty(prefix) ? $"/{entitySetName}" : $"/{prefix}/{entitySetName}";
            return new RouteEndpoint(
                _ => Task.CompletedTask,
                RoutePatternFactory.Parse(raw),
                0,
                new EndpointMetadataCollection(
                    new HttpMethodMetadata(["GET"]),
                    new TestRoutingMetadata(prefix, model, new ODataPathTemplate(new EntitySetSegmentTemplate(entitySet)))),
                raw);
        }

        private static IEdmModel CreateModel(string entitySetName)
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<SampleEntity>(entitySetName);
            return builder.GetEdmModel();
        }

        private static TestEndpointDataSource CreateEndpointDataSource(string prefix, string entitySetName, IEdmModel model)
        {
            var entitySet = model.EntityContainer.FindEntitySet(entitySetName);
            var raw = $"/{prefix}/{entitySetName}";
            var endpoint = new RouteEndpoint(
                _ => Task.CompletedTask,
                RoutePatternFactory.Parse(raw),
                0,
                new EndpointMetadataCollection(
                    new HttpMethodMetadata(["GET"]),
                    new TestRoutingMetadata(prefix, model, new ODataPathTemplate(new EntitySetSegmentTemplate(entitySet)))),
                raw);
            return new TestEndpointDataSource([endpoint]);
        }

        private sealed class SampleEntity
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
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

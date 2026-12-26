// -----------------------------------------------------------------------------
// <copyright file="EnhancedSwaggerODataGeneratorTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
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
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.SwaggerODataGenerator
{
    [TestClass]
    public class EnhancedSwaggerODataGeneratorTests
    {
        [TestMethod]
        public void GetSwagger_CachesDocumentUntilChangeTokenFires_AndSeparatesByHostAndBasePath()
        {
            var model = CreateComplexEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            using var dataSource = new ReloadableEndpointDataSource(
                [CreateEndpoint("odata", "/odata/Products", "GET", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)))]);

            var filterSpy = new CountingDocumentFilter();
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddSingleton<EndpointDataSource>(dataSource);
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Cached API", Version = "v1" });
                opt.ConfigureSwaggerGen = s => s.AddDocumentFilterInstance(filterSpy);
            });

            using var provider = services.BuildServiceProvider();

            var doc1 = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            var doc2 = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            Assert.AreSame(doc1, doc2);
            Assert.AreEqual(1, filterSpy.InvocationCount);
            Assert.Contains("/Products", doc1.Paths.Keys);
            Assert.DoesNotContain("/Categories", doc1.Paths.Keys);

            var docOtherHost = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1", host: "https://api.example.com", basePath: "/sub");
            Assert.AreNotSame(doc1, docOtherHost);
            Assert.AreEqual("https://api.example.com/sub/odata", docOtherHost.Servers![0].Url);
            Assert.AreEqual(2, filterSpy.InvocationCount);

            var categoriesSet = model.EntityContainer.FindEntitySet("Categories")!;
            dataSource.Update([
                CreateEndpoint("odata", "/odata/Products", "GET", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet))),
                CreateEndpoint("odata", "/odata/Categories", "GET", model, new ODataPathTemplate(new EntitySetSegmentTemplate(categoriesSet)))
            ]);

            var doc3 = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            Assert.AreNotSame(doc1, doc3);
            Assert.Contains("/Categories", doc3.Paths.Keys);
            Assert.AreEqual(3, filterSpy.InvocationCount);
        }

        [TestMethod]
        public void GetSwagger_WithCachingDisabled_RegeneratesEachCall()
        {
            var model = CreateComplexEdmModel();
            var options = new SwaggerODataGeneratorOptions { EnableDocumentCaching = false };
            options.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "Uncached", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

            var doc1 = generator.GetSwagger("v1");
            var doc2 = generator.GetSwagger("v1");

            Assert.AreNotSame(doc1, doc2);
        }

        [TestMethod]
        public async Task GetSwagger_ExecutesSyncAndAsyncCustomDocumentFilters_WithoutDuplicatingODataQueryOptions()
        {
            var model = CreateComplexEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            using var dataSource = new ReloadableEndpointDataSource(
                [CreateEndpoint("odata", "/odata/Products", "GET", model, new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet)))]);

            var syncFilter = new CountingDocumentFilter();
            var asyncFilter = new CountingAsyncDocumentFilter();

            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddSingleton<EndpointDataSource>(dataSource);
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Filtered API", Version = "v1" });
                opt.ConfigureSwaggerGen = s =>
                {
                    s.AddDocumentFilterInstance(syncFilter);
                    s.AddDocumentAsyncFilterInstance(asyncFilter);
                };
            });

            using var provider = services.BuildServiceProvider();
            var generator = provider.GetRequiredService<IAsyncSwaggerProvider>();

            var document = await generator.GetSwaggerAsync("v1");

            Assert.AreEqual(1, syncFilter.InvocationCount);
            Assert.AreEqual("v1", syncFilter.LastDocumentName);
            Assert.AreEqual(1, asyncFilter.InvocationCount);
            Assert.AreEqual("custom-sync", document.Info.Description);

            var getProducts = document.Paths["/Products"].Operations![HttpMethod.Get];
            Assert.ContainsSingle(p => p.Name == "$filter", getProducts.Parameters!);
            Assert.ContainsSingle(p => p.Name == "$format", getProducts.Parameters!);
        }

        [TestMethod]
        public async Task GetSwagger_DelegatesHybridNonODataDocumentsToSwashbuckleSwaggerGenerator()
        {
            var model = CreateComplexEdmModel();
            var services = new ServiceCollection();
            services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment("TestApp"));
            services.AddSingleton<IApiDescriptionGroupCollectionProvider>(new EmptyApiDescriptionGroupCollectionProvider());
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("odata-v1", "odata", new OpenApiInfo { Title = "OData API", Version = "v1" });
                opt.ConfigureSwaggerGen = s => s.SwaggerDoc("non-odata", new OpenApiInfo { Title = "REST API", Version = "v1" });
            });

            using var provider = services.BuildServiceProvider();
            var swaggerProvider = provider.GetRequiredService<ISwaggerProvider>();
            var asyncProvider = provider.GetRequiredService<IAsyncSwaggerProvider>();

            var odataDoc = swaggerProvider.GetSwagger("odata-v1");
            var restDoc = swaggerProvider.GetSwagger("non-odata");
            var restDocAsync = await asyncProvider.GetSwaggerAsync("non-odata");

            Assert.AreEqual("OData API", odataDoc.Info.Title);
            Assert.AreEqual("REST API", restDoc.Info.Title);
            Assert.AreEqual("REST API", restDocAsync.Info.Title);
            Assert.Throws<InvalidOperationException>(() => swaggerProvider.GetSwagger("missing-doc"));
        }

        [TestMethod]
        public void GetSwagger_NormalizesServerUrlsAndHonorsHostAndBasePath()
        {
            var model = CreateComplexEdmModel();
            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v2"] = ("/api/v2/", new OpenApiInfo { Title = "V2", Version = "2.0" });
            options.SwaggerDocs["root"] = (string.Empty, new OpenApiInfo { Title = "Root", Version = "1.0" });
            options.EdmModels["api/v2"] = model;
            options.EdmModels[string.Empty] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

            Assert.AreEqual("/api/v2", generator.GetSwagger("v2").Servers![0].Url);
            Assert.AreEqual("/", generator.GetSwagger("root").Servers![0].Url);
            Assert.AreEqual("/sub/api/v2", generator.GetSwagger("v2", host: null, basePath: "/sub/").Servers![0].Url);
            Assert.AreEqual("https://example.org/sub/api/v2", generator.GetSwagger("v2", host: "https://example.org", basePath: "/sub/").Servers![0].Url);
            Assert.AreEqual("https://localhost:5001/api/v2", generator.GetSwagger("v2", host: "localhost:5001").Servers![0].Url);
        }

        [TestMethod]
        public void GetSwagger_WithMediaEntitySetDerivedEntitySetAndSingleton_ProducesValidOpenApi30And31()
        {
            var model = CreateMediaEdmModel();
            var options = new SwaggerODataGeneratorOptions
            {
                GenerateAdditionalODataPaths = true
            };
            options.SwaggerDocs["media"] = ("odata", new OpenApiInfo { Title = "Media API", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

            var document = generator.GetSwagger("media");

            Assert.Contains("/Photos({Photo-Id})/$value", document.Paths.Keys);
            Assert.Contains("/HdPhotos({HdPhoto-Id})/$value", document.Paths.Keys);
            Assert.Contains("/ProfilePhoto", document.Paths.Keys);
            Assert.Contains("/ProfilePhoto/$value", document.Paths.Keys);
            Assert.Contains("/ProfilePhoto/Thumbnail", document.Paths.Keys);

            AssertValidOpenApiDocument(document);
        }

        [TestMethod]
        public void GetSwagger_SingletonsDoNotReceiveCollectionQueryOptions_WhileEntitySetsReceiveFormatAndPagination()
        {
            var model = CreateComplexEdmModel();
            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "API", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

            var document = generator.GetSwagger("v1");

            var productsGet = document.Paths["/Products"].Operations![HttpMethod.Get];
            Assert.Contains(p => p.Name == "$filter", productsGet.Parameters!);
            Assert.Contains(p => p.Name == "$format", productsGet.Parameters!);
            Assert.Contains("@odata.count", productsGet.Responses!["200"]!.Description!);

            var singletonGet = document.Paths["/FeaturedProduct"].Operations![HttpMethod.Get];
            Assert.DoesNotContain(p => p.Name == "$filter", singletonGet.Parameters ?? []);
            Assert.DoesNotContain(p => p.Name == "$top", singletonGet.Parameters ?? []);
            Assert.DoesNotContain(p => p.Name == "$skip", singletonGet.Parameters ?? []);

            // Collection navigation under a keyed entity still receives $format and pagination.
            var navCollectionGet = document.Paths["/Categories({Category-Id})/Products"].Operations![HttpMethod.Get];
            Assert.Contains(p => p.Name == "$format", navCollectionGet.Parameters!);
            Assert.Contains("@odata.count", navCollectionGet.Responses!["200"]!.Description!);
        }

        [TestMethod]
        public void GetSwagger_InMinimalDiContainerWithoutWebHostEnvironment_StillExecutesCustomDocumentFilters()
        {
            var model = CreateComplexEdmModel();
            var filterSpy = new CountingDocumentFilter();
            var services = new ServiceCollection();
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddSwaggerGenForOData(opt =>
            {
                opt.AddDocument("v1", "odata", new OpenApiInfo { Title = "Minimal DI", Version = "v1" });
                opt.ConfigureSwaggerGen = s => s.AddDocumentFilterInstance(filterSpy);
            });

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            Assert.AreEqual(1, filterSpy.InvocationCount);
            Assert.AreEqual("custom-sync", doc.Info.Description);
        }

        [TestMethod]
        public void GetSwagger_AdditionalPathsOptIn_GeneratesValidPathsForCompositeKeysSharedTypesDerivedTypesEnumsCyclicComplexAndRefs()
        {
            var model = CreateComplexEdmModel();

            var defaultOptions = new SwaggerODataGeneratorOptions();
            defaultOptions.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "Default", Version = "v1" });
            defaultOptions.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var defaultDoc = new EnhancedSwaggerODataGenerator(Options.Create(defaultOptions), sp).GetSwagger("v1");
            Assert.DoesNotContain("/Products({Product-Id})/Name", defaultDoc.Paths.Keys);

            var optInOptions = new SwaggerODataGeneratorOptions
            {
                GenerateAdditionalODataPaths = true,
                ConfigureOpenApiConvertSettings = s => s.ShowSchemaExamples = false
            };
            optInOptions.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "Additional", Version = "v1" });
            optInOptions.EdmModels["odata"] = model;

            var fullDoc = new EnhancedSwaggerODataGenerator(Options.Create(optInOptions), sp).GetSwagger("v1");

            // Shared entity type across Products and ArchivedProducts produces distinct paths and unique OperationIds.
            Assert.Contains("/Products({Product-Id})/Name", fullDoc.Paths.Keys);
            Assert.Contains("/ArchivedProducts({Product-Id})/Name", fullDoc.Paths.Keys);
            Assert.AreNotEqual(
                fullDoc.Paths["/Products({Product-Id})/Name"].Operations![HttpMethod.Get].OperationId,
                fullDoc.Paths["/ArchivedProducts({Product-Id})/Name"].Operations![HttpMethod.Get].OperationId);

            // Non-media entity does NOT get entity-level /$value.
            Assert.DoesNotContain("/Products({Product-Id})/$value", fullDoc.Paths.Keys);

            // Derived entity set includes inherited Name property from base Product.
            Assert.Contains("/SpecialProducts({SpecialProduct-Id})/Name", fullDoc.Paths.Keys);
            Assert.Contains("/SpecialProducts({SpecialProduct-Id})/DiscountCode", fullDoc.Paths.Keys);

            // Composite key entity set gets both key path parameters on generated property paths.
            var compositePropPath = fullDoc.Paths.Keys.Single(k => k.StartsWith("/OrderItems(", StringComparison.Ordinal) && k.EndsWith("/Quantity", StringComparison.Ordinal));
            var compositeOp = fullDoc.Paths[compositePropPath].Operations![HttpMethod.Get];
            Assert.Contains(p => p.Name == "OrderId" && p.In == ParameterLocation.Path && p.Required, compositeOp.Parameters!);
            Assert.Contains(p => p.Name == "LineNumber" && p.In == ParameterLocation.Path && p.Required, compositeOp.Parameters!);

            // Single nav $ref has GET/PUT/DELETE with request body on PUT; collection nav $ref has GET/POST/DELETE with request body on POST.
            var singleRefOps = fullDoc.Paths["/Products({Product-Id})/Category/$ref"].Operations!;
            Assert.IsTrue(singleRefOps.ContainsKey(HttpMethod.Get));
            Assert.IsTrue(singleRefOps.ContainsKey(HttpMethod.Put));
            Assert.IsTrue(singleRefOps.ContainsKey(HttpMethod.Delete));
            Assert.IsNotNull(singleRefOps[HttpMethod.Put].RequestBody);

            var collRefOps = fullDoc.Paths["/Categories({Category-Id})/Products/$ref"].Operations!;
            Assert.IsTrue(collRefOps.ContainsKey(HttpMethod.Get));
            Assert.IsTrue(collRefOps.ContainsKey(HttpMethod.Post));
            Assert.IsTrue(collRefOps.ContainsKey(HttpMethod.Delete));
            Assert.IsNotNull(collRefOps[HttpMethod.Post].RequestBody);

            // Nullable enum & recursive complex type serialize cleanly without stack overflow.
            Assert.Contains("/Products({Product-Id})/Status", fullDoc.Paths.Keys);
            Assert.Contains("/Products({Product-Id})/Metadata", fullDoc.Paths.Keys);

            AssertValidOpenApiDocument(fullDoc);
        }

        [TestMethod]
        public void GetSwagger_EndpointWithExtraHttpMethod_CreatesDefaultOperationWithRequiredPathParameters()
        {
            var model = CreateComplexEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            var keyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{Id}" }, productsSet.EntityType, productsSet);
            var template = new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate);

            using var dataSource = new ReloadableEndpointDataSource([
                CreateEndpoint("odata", "/odata/Products({Id})", "GET", model, template),
                CreateEndpoint("odata", "/odata/Products({Id})", "HEAD", model, template)
            ]);

            var services = new ServiceCollection();
            services.AddSingleton<EndpointDataSource>(dataSource);
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddEnhancedSwaggerGenOData(opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "Head API", Version = "v1" }));

            using var provider = services.BuildServiceProvider();
            var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

            var headOp = doc.Paths["/Products({Id})"].Operations![HttpMethod.Head];
            Assert.Contains(p => p.Name == "Id" && p.In == ParameterLocation.Path && p.Required, headOp.Parameters!);
            AssertValidOpenApiDocument(doc);
        }

        [TestMethod]
        public async Task GetSwagger_CoversAllPrimitiveTypesKeyAsSegmentAdditionalPathsAndUnknownEdmError()
        {
            var model = new EdmModel();
            var allTypes = new EdmEntityType("Ns", "AllTypes");
            var id = allTypes.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            allTypes.AddKeys(id);
            allTypes.AddStructuralProperty("Flag", EdmPrimitiveTypeKind.Boolean);
            allTypes.AddStructuralProperty("ByteVal", EdmPrimitiveTypeKind.Byte);
            allTypes.AddStructuralProperty("SByteVal", EdmPrimitiveTypeKind.SByte);
            allTypes.AddStructuralProperty("ShortVal", EdmPrimitiveTypeKind.Int16);
            allTypes.AddStructuralProperty("LongVal", EdmPrimitiveTypeKind.Int64);
            allTypes.AddStructuralProperty("FloatVal", EdmPrimitiveTypeKind.Single);
            allTypes.AddStructuralProperty("DoubleVal", EdmPrimitiveTypeKind.Double);
            allTypes.AddStructuralProperty("DecimalVal", EdmPrimitiveTypeKind.Decimal);
            allTypes.AddStructuralProperty("DateVal", EdmPrimitiveTypeKind.Date);
            allTypes.AddStructuralProperty("DateTimeOffsetVal", EdmPrimitiveTypeKind.DateTimeOffset);
            allTypes.AddStructuralProperty("TimeVal", EdmPrimitiveTypeKind.TimeOfDay);
            allTypes.AddStructuralProperty("DurationVal", EdmPrimitiveTypeKind.Duration);
            allTypes.AddStructuralProperty("GuidVal", EdmPrimitiveTypeKind.Guid);
            allTypes.AddStructuralProperty("BinaryVal", EdmPrimitiveTypeKind.Binary);
            model.AddElement(allTypes);

            var container = new EdmEntityContainer("Ns", "Container");
            container.AddEntitySet("AllTypes", allTypes);
            model.AddElement(container);

            var options = new SwaggerODataGeneratorOptions
            {
                GenerateAdditionalODataPaths = true,
                EnableDocumentCaching = true,
                ConfigureOpenApiConvertSettings = s => s.EnableKeyAsSegment = true
            };
            options.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "All Types", Version = "v1" });
            options.SwaggerDocs["missing"] = ("no-such-route", new OpenApiInfo { Title = "Missing", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

            var doc = await generator.GetSwaggerAsync("v1");
            Assert.Contains("/AllTypes/{AllTypes-Id}/GuidVal", doc.Paths.Keys);
            AssertValidOpenApiDocument(doc);

            Assert.Throws<InvalidOperationException>(() => generator.GetSwagger("missing"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GetSwaggerAsync("missing"));
        }

        internal static void AssertValidOpenApiDocument(OpenApiDocument document)
        {
            var validationErrors = document.Validate(ValidationRuleSet.GetDefaultRuleSet()).ToList();
            Assert.IsEmpty(validationErrors, string.Join("; ", validationErrors.Select(e => $"{e.Pointer}: {e.Message}")));

            foreach (var version in new[] { OpenApiSpecVersion.OpenApi3_0, OpenApiSpecVersion.OpenApi3_1 })
            {
                using var sw = new StringWriter();
                document.SerializeAs(version, new OpenApiJsonWriter(sw));
                var json = sw.ToString();
                var parsed = OpenApiDocument.Parse(json, "json");
                Assert.IsNotNull(parsed.Document, $"Failed to parse {version} output.");
                var errors = parsed.Diagnostic?.Errors ?? [];
                Assert.IsEmpty(errors, $"{version} parse errors: " + string.Join("; ", errors.Select(e => $"{e.Pointer}: {e.Message}")));
            }
        }

        private static EdmModel CreateMediaEdmModel()
        {
            var model = new EdmModel();
            var mediaType = new EdmEntityType("Ns", "Photo", baseType: null, isAbstract: false, isOpen: false, hasStream: true);
            var id = mediaType.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            mediaType.AddKeys(id);
            mediaType.AddStructuralProperty("Title", EdmPrimitiveTypeKind.String);
            mediaType.AddStructuralProperty("Thumbnail", EdmPrimitiveTypeKind.Stream);
            model.AddElement(mediaType);

            var derivedMedia = new EdmEntityType("Ns", "HdPhoto", baseType: mediaType, isAbstract: false, isOpen: false, hasStream: true);
            derivedMedia.AddStructuralProperty("Resolution", EdmPrimitiveTypeKind.String);
            model.AddElement(derivedMedia);

            var container = new EdmEntityContainer("Ns", "Container");
            container.AddEntitySet("Photos", mediaType);
            container.AddEntitySet("HdPhotos", derivedMedia);
            container.AddSingleton("ProfilePhoto", mediaType);
            model.AddElement(container);

            return model;
        }

        private static EdmModel CreateComplexEdmModel()
        {
            var model = new EdmModel();

            var statusEnum = new EdmEnumType("Ns", "ProductStatus");
            statusEnum.AddMember("Draft", new EdmEnumMemberValue(0));
            statusEnum.AddMember("Active", new EdmEnumMemberValue(1));
            model.AddElement(statusEnum);

            var nodeComplex = new EdmComplexType("Ns", "MetadataNode");
            nodeComplex.AddStructuralProperty("Key", EdmPrimitiveTypeKind.String);
            nodeComplex.AddStructuralProperty("Parent", new EdmComplexTypeReference(nodeComplex, isNullable: true));
            model.AddElement(nodeComplex);

            var category = new EdmEntityType("Ns", "Category");
            var catId = category.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            category.AddKeys(catId);
            category.AddStructuralProperty("Title", EdmPrimitiveTypeKind.String);
            model.AddElement(category);

            var product = new EdmEntityType("Ns", "Product");
            var prodId = product.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            product.AddKeys(prodId);
            product.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            product.AddStructuralProperty("Status", new EdmEnumTypeReference(statusEnum, isNullable: true));
            product.AddStructuralProperty("Tags", new EdmCollectionTypeReference(new EdmCollectionType(EdmCoreModel.Instance.GetString(isNullable: false))));
            product.AddStructuralProperty("Metadata", new EdmComplexTypeReference(nodeComplex, isNullable: true));
            var catNav = product.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Category",
                Target = category,
                TargetMultiplicity = EdmMultiplicity.ZeroOrOne
            });
            model.AddElement(product);

            var catProductsNav = category.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Products",
                Target = product,
                TargetMultiplicity = EdmMultiplicity.Many
            });

            var specialProduct = new EdmEntityType("Ns", "SpecialProduct", baseType: product);
            specialProduct.AddStructuralProperty("DiscountCode", EdmPrimitiveTypeKind.String);
            model.AddElement(specialProduct);

            var orderItem = new EdmEntityType("Ns", "OrderItem");
            var orderId = orderItem.AddStructuralProperty("OrderId", EdmPrimitiveTypeKind.Int32);
            var lineNum = orderItem.AddStructuralProperty("LineNumber", EdmPrimitiveTypeKind.Int32);
            orderItem.AddKeys(orderId, lineNum);
            orderItem.AddStructuralProperty("Quantity", EdmPrimitiveTypeKind.Int32);
            model.AddElement(orderItem);

            var container = new EdmEntityContainer("Ns", "Container");
            var productsSet = container.AddEntitySet("Products", product);
            container.AddEntitySet("ArchivedProducts", product);
            container.AddEntitySet("SpecialProducts", specialProduct);
            var categoriesSet = container.AddEntitySet("Categories", category);
            container.AddEntitySet("OrderItems", orderItem);
            container.AddSingleton("FeaturedProduct", product);
            productsSet.AddNavigationTarget(catNav, categoriesSet);
            categoriesSet.AddNavigationTarget(catProductsNav, productsSet);
            model.AddElement(container);

            return model;
        }

        private static RouteEndpoint CreateEndpoint(
            string prefix,
            string rawText,
            string httpMethod,
            IEdmModel model,
            ODataPathTemplate template)
        {
            var pattern = RoutePatternFactory.Parse(rawText);
            var metadata = new EndpointMetadataCollection(
                new HttpMethodMetadata([httpMethod]),
                new TestRoutingMetadata(prefix, model, template));

            return new RouteEndpoint(_ => Task.CompletedTask, pattern, 0, metadata, rawText);
        }

        private sealed class CountingDocumentFilter : IDocumentFilter
        {
            public int InvocationCount { get; private set; }
            public string? LastDocumentName { get; private set; }

            public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
            {
                this.InvocationCount++;
                this.LastDocumentName = context.DocumentName;
                swaggerDoc.Info.Description = "custom-sync";
            }
        }

        private sealed class CountingAsyncDocumentFilter : IDocumentAsyncFilter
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

        private sealed class ReloadableEndpointDataSource(List<Endpoint> initialEndpoints) : EndpointDataSource, IDisposable
        {
            private CancellationTokenSource cts = new();
            private IReadOnlyList<Endpoint> endpointsValue = initialEndpoints;

            public override IChangeToken GetChangeToken() => new CancellationChangeToken(this.cts.Token);

            public override IReadOnlyList<Endpoint> Endpoints => this.endpointsValue;

            public void Update(List<Endpoint> newEndpoints)
            {
                var previous = this.cts;
                this.endpointsValue = newEndpoints;
                this.cts = new CancellationTokenSource();
                previous.Cancel();
                previous.Dispose();
            }

            public void Dispose() => this.cts.Dispose();
        }

        private sealed class TestRoutingMetadata(string prefix, IEdmModel model, ODataPathTemplate template) : IODataRoutingMetadata
        {
            public string Prefix { get; } = prefix;
            public IEdmModel Model { get; } = model;
            public ODataPathTemplate Template { get; } = template;
            public bool IsConventional => true;
        }

        private sealed class EmptyApiDescriptionGroupCollectionProvider : IApiDescriptionGroupCollectionProvider
        {
            public ApiDescriptionGroupCollection ApiDescriptionGroups { get; } = new([], 1);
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

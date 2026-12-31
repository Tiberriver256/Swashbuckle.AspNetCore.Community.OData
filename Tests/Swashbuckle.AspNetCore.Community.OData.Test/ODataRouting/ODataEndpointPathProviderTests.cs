// -----------------------------------------------------------------------------
// <copyright file="ODataEndpointPathProviderTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi.OData;
using Microsoft.OpenApi.OData.Edm;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.ODataRouting;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.ODataRouting
{
    [TestClass]
    public class ODataEndpointPathProviderTests
    {
        [TestMethod]
        public void GetPaths_WithNoEndpoints_ReturnsEmptyList()
        {
            var model = CreateSampleEdmModel();
            var endpointDataSource = new TestEndpointDataSource([]);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");
            var settings = new OpenApiConvertSettings();

            var paths = provider.GetPaths(model, settings);

            Assert.IsEmpty(paths);
        }

        [TestMethod]
        public void GetPaths_WithODataEndpoints_ReturnsPaths()
        {
            var model = CreateSampleEdmModel();
            var endpoints = CreateSampleODataEndpoints("odata", model);
            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");
            var settings = new OpenApiConvertSettings();

            var paths = provider.GetPaths(model, settings).ToList();

            Assert.IsNotEmpty(paths);
            Assert.Contains(p => p.PathTemplate == "/Products", paths);
            Assert.Contains(p => p.PathTemplate == "/Products({key})", paths);
        }

        [TestMethod]
        public void GetPaths_WithDifferentPrefix_FiltersByPrefix()
        {
            var model = CreateSampleEdmModel();
            var endpoints = new List<Endpoint>
            {
                CreateODataEndpoint("odata", "/odata/Products", model),
                CreateODataEndpoint("v1", "/v1/Products", model)
            };
            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "v1");
            var settings = new OpenApiConvertSettings();

            var paths = provider.GetPaths(model, settings).ToList();

            Assert.HasCount(1, paths);
            Assert.IsTrue(paths.All(p => p.PathTemplate == "/Products"));
        }

        [TestMethod]
        public void GetPaths_WithEmptyRootPrefix_ExcludesNonEmptyPrefixEndpoints()
        {
            var model = CreateSampleEdmModel();
            var endpoints = new List<Endpoint>
            {
                CreateODataEndpoint(string.Empty, "/Products", model),
                CreateODataEndpoint("admin", "/admin/Categories", model),
                CreateODataEndpoint("v1", "/v1/Products", model)
            };
            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, string.Empty);

            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            Assert.HasCount(1, paths);
            Assert.AreEqual("/Products", paths[0].PathTemplate);
        }

        [TestMethod]
        public void GetPaths_NormalizesSlashesAndWhitespaceInPrefix_AndGuardsNullMetadataPrefix()
        {
            var model = CreateSampleEdmModel();
            var endpoints = new List<Endpoint>
            {
                CreateODataEndpoint(" /api/v2/ ", "/api/v2/Products", model),
                CreateODataEndpoint(null!, "/Categories", model)
            };
            var endpointDataSource = new TestEndpointDataSource(endpoints);

            var v2Provider = new ODataEndpointPathProvider(model, endpointDataSource, "api/v2");
            var v2Paths = v2Provider.GetPaths(model, new OpenApiConvertSettings()).ToList();
            Assert.HasCount(1, v2Paths);
            Assert.AreEqual("/Products", v2Paths[0].PathTemplate);

            var rootProvider = new ODataEndpointPathProvider(model, endpointDataSource, " / ");
            var rootPaths = rootProvider.GetPaths(model, new OpenApiConvertSettings()).ToList();
            Assert.HasCount(1, rootPaths);
            Assert.AreEqual("/Categories", rootPaths[0].PathTemplate);
        }

        [TestMethod]
        public void GetPaths_CapturesHttpMethods_CaseInsensitivelyWithoutDuplicates()
        {
            var model = CreateSampleEdmModel();
            var endpoints = new List<Endpoint>
            {
                CreateODataEndpointWithMethod("odata", "/odata/Products", "get", model),
                CreateODataEndpointWithMethod("odata", "/odata/products", "GET", model),
                CreateODataEndpointWithMethod("odata", "/odata/Products", "post", model),
                CreateODataEndpointWithMethod("odata", "/odata/PRODUCTS", "POST", model)
            };
            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");

            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            Assert.HasCount(1, paths);
            var productPath = paths[0];
            Assert.HasCount(2, productPath.HttpMethods);
            Assert.Contains("GET", productPath.HttpMethods);
            Assert.Contains("POST", productPath.HttpMethods);
        }

        [TestMethod]
        public void GetPaths_MergesDuplicatePaths()
        {
            var model = CreateSampleEdmModel();
            var endpoints = new List<Endpoint>
            {
                CreateODataEndpointWithMethod("odata", "/odata/Products({key})", "GET", model),
                CreateODataEndpointWithMethod("odata", "/odata/Products({key})", "PUT", model),
                CreateODataEndpointWithMethod("odata", "/odata/Products({key})", "PATCH", model),
                CreateODataEndpointWithMethod("odata", "/odata/Products({key})", "DELETE", model)
            };
            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");

            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            var singleProductPath = paths.Single(p => p.PathTemplate?.Contains("({key})") == true);
            Assert.HasCount(4, singleProductPath.HttpMethods);
            Assert.Contains("GET", singleProductPath.HttpMethods);
            Assert.Contains("PUT", singleProductPath.HttpMethods);
            Assert.Contains("PATCH", singleProductPath.HttpMethods);
            Assert.Contains("DELETE", singleProductPath.HttpMethods);
        }

        [TestMethod]
        public void GetPaths_SkipsPathWithUnrecognizedPrimitivePropertyOrNonEntityCastSegment()
        {
            var model = CreateRichEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            var productType = productsSet.EntityType;
            var nameProp = (IEdmStructuralProperty)productType.FindProperty("Name")!;
            var addressProp = (IEdmStructuralProperty)productType.FindProperty("Address")!;
            var addressComplex = addressProp.Type.AsComplex().ComplexDefinition();
            var keyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, productType, productsSet);

            var endpoints = new List<Endpoint>
            {
                CreateEndpointFromTemplate("odata", "/odata/Products({key})", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate)),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Name", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new PropertySegmentTemplate(nameProp))),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Name/$value", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new PropertySegmentTemplate(nameProp), new ValueSegmentTemplate(nameProp.Type.Definition))),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Address/Ns.Address", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new PropertySegmentTemplate(addressProp), new CastSegmentTemplate(addressComplex, addressComplex, productsSet)))
            };

            var endpointDataSource = new TestEndpointDataSource(endpoints);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");

            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            Assert.HasCount(1, paths);
            Assert.AreEqual("/Products({key})", paths[0].PathTemplate);
            Assert.AreEqual(ODataPathKind.Entity, paths[0].Kind);
        }

        [TestMethod]
        public void GetPaths_TranslatesNavigationLinkFunctionComplexStreamAndCountSegmentsAccurately()
        {
            var model = CreateRichEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            var productType = productsSet.EntityType;
            var photosSet = model.EntityContainer.FindEntitySet("Photos")!;
            var photoType = photosSet.EntityType;
            var categoryNav = productType.NavigationProperties().Single(n => n.Name == "Category");
            var tagsNav = productType.NavigationProperties().Single(n => n.Name == "RelatedPhotos");
            var addressProp = (IEdmStructuralProperty)productType.FindProperty("Address")!;
            var thumbProp = (IEdmStructuralProperty)photoType.FindProperty("Thumbnail")!;
            var searchFunc = model.SchemaElements.OfType<IEdmFunction>().Single(f => f.Name == "Search");
            var keyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, productType, productsSet);
            var photoKeyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, photoType, photosSet);
            var navLinkWithKey = new NavigationLinkSegmentTemplate(tagsNav, photosSet)
            {
                Key = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{relatedKey}" }, photoType, photosSet)
            };

            var endpoints = new List<Endpoint>
            {
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Category/$ref", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new NavigationLinkSegmentTemplate(categoryNav, model.EntityContainer.FindEntitySet("Categories")))),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/RelatedPhotos({relatedKey})/$ref", "DELETE", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, navLinkWithKey)),
                CreateEndpointFromTemplate("odata", "/odata/Products/Ns.Search(query={q})", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), new FunctionSegmentTemplate(new Dictionary<string, string> { ["query"] = "{q}" }, searchFunc, productsSet))),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Address", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new PropertySegmentTemplate(addressProp))),
                CreateEndpointFromTemplate("odata", "/odata/Photos({key})/Thumbnail", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(photosSet), photoKeyTemplate, new PropertySegmentTemplate(thumbProp))),
                CreateEndpointFromTemplate("odata", "/odata/Photos({key})/$value", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(photosSet), photoKeyTemplate, new ValueSegmentTemplate(photoType))),
                CreateEndpointFromTemplate("odata", "/odata/Products/$count", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), CountSegmentTemplate.Instance)),
                CreateEndpointFromTemplate("odata", "/odata/$metadata", "GET", model,
                    new ODataPathTemplate(MetadataSegmentTemplate.Instance))
            };

            var provider = new ODataEndpointPathProvider(model, new TestEndpointDataSource(endpoints), "odata");
            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            Assert.HasCount(8, paths);
            Assert.AreEqual(ODataPathKind.Ref, paths.Single(p => p.PathTemplate == "/Products({key})/Category/$ref").Kind);
            Assert.AreEqual(ODataPathKind.Ref, paths.Single(p => p.PathTemplate == "/Products({key})/RelatedPhotos({relatedKey})/$ref").Kind);

            var funcPath = paths.Single(p => p.PathTemplate == "/Products/Ns.Search(query={q})");
            var opSeg = funcPath.LastSegment as ODataOperationSegment;
            Assert.IsNotNull(opSeg);
            Assert.IsNotNull(opSeg.ParameterMappings);
            Assert.AreEqual("q", opSeg.ParameterMappings["query"]);

            Assert.AreEqual(ODataPathKind.ComplexProperty, paths.Single(p => p.PathTemplate == "/Products({key})/Address").Kind);
            Assert.AreEqual(ODataPathKind.MediaEntity, paths.Single(p => p.PathTemplate == "/Photos({key})/Thumbnail").Kind);
            Assert.AreEqual(ODataPathKind.MediaEntity, paths.Single(p => p.PathTemplate == "/Photos({key})/$value").Kind);
            Assert.AreEqual(ODataPathKind.DollarCount, paths.Single(p => p.PathTemplate == "/Products/$count").Kind);
            Assert.AreEqual(ODataPathKind.Metadata, paths.Single(p => p.PathTemplate == "/$metadata").Kind);
        }

        [TestMethod]
        public void GetPaths_TranslatesSingletonNavigationCastActionImportsAndDefaultGetMethod()
        {
            var model = CreateRichEdmModel();
            var productsSet = model.EntityContainer.FindEntitySet("Products")!;
            var productType = productsSet.EntityType;
            var derivedProduct = new EdmEntityType("Ns", "SpecialProduct", baseType: productType);
            model.AddElement(derivedProduct);

            var singleton = ((EdmEntityContainer)model.EntityContainer).AddSingleton("Featured", productType);
            var action = new EdmAction("Ns", "Reset", returnType: null, isBound: true, entitySetPathExpression: null);
            action.AddParameter("bindingParameter", new EdmEntityTypeReference(productType, false));
            model.AddElement(action);

            var unboundFunc = new EdmFunction("Ns", "GetVersion", EdmCoreModel.Instance.GetString(false), isBound: false, entitySetPathExpression: null, isComposable: false);
            unboundFunc.AddParameter("tag", EdmCoreModel.Instance.GetString(false));
            model.AddElement(unboundFunc);
            var funcImport = ((EdmEntityContainer)model.EntityContainer).AddFunctionImport("GetVersion", unboundFunc, entitySet: null);

            var unboundAction = new EdmAction("Ns", "Rebuild", returnType: null, isBound: false, entitySetPathExpression: null);
            model.AddElement(unboundAction);
            var actionImport = ((EdmEntityContainer)model.EntityContainer).AddActionImport("Rebuild", unboundAction);

            var categoryNav = productType.NavigationProperties().Single(n => n.Name == "Category");
            var keyTemplate = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, productType, productsSet);

            var noMethodEndpoint = new RouteEndpoint(
                _ => throw new NotImplementedException(),
                RoutePatternFactory.Parse("/odata/Featured"),
                0,
                new EndpointMetadataCollection(new TestODataRoutingMetadata("odata", model, new ODataPathTemplate(new SingletonSegmentTemplate(singleton)))),
                "Singleton");

            var endpoints = new List<Endpoint>
            {
                noMethodEndpoint,
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Category", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new NavigationSegmentTemplate(categoryNav, model.EntityContainer.FindEntitySet("Categories")))),
                CreateEndpointFromTemplate("odata", "/odata/Products/Ns.SpecialProduct", "GET", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), new CastSegmentTemplate(derivedProduct, productType, productsSet))),
                CreateEndpointFromTemplate("odata", "/odata/Products({key})/Ns.Reset", "POST", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), keyTemplate, new ActionSegmentTemplate(action, navigationSource: null))),
                CreateEndpointFromTemplate("odata", "/odata/GetVersion(tag={t})", "GET", model,
                    new ODataPathTemplate(new FunctionImportSegmentTemplate(new Dictionary<string, string> { ["tag"] = "{t}" }, funcImport, navigationSource: null))),
                CreateEndpointFromTemplate("odata", "/odata/Rebuild", "POST", model,
                    new ODataPathTemplate(new ActionImportSegmentTemplate(actionImport, navigationSource: null))),
                CreateEndpointFromTemplate("odata", "/odata/Empty", "GET", model, [])
            };

            var provider = new ODataEndpointPathProvider(model, new TestEndpointDataSource(endpoints), "odata");
            var paths = provider.GetPaths(model, new OpenApiConvertSettings()).ToList();

            Assert.HasCount(6, paths);
            var singletonPath = paths.Single(p => p.PathTemplate == "/Featured");
            Assert.AreEqual(ODataPathKind.Singleton, singletonPath.Kind);
            Assert.Contains("GET", singletonPath.HttpMethods);
            Assert.AreEqual(ODataPathKind.NavigationProperty, paths.Single(p => p.PathTemplate == "/Products({key})/Category").Kind);
            Assert.AreEqual(ODataPathKind.TypeCast, paths.Single(p => p.PathTemplate == "/Products/Ns.SpecialProduct").Kind);
            Assert.AreEqual(ODataPathKind.Operation, paths.Single(p => p.PathTemplate == "/Products({key})/Ns.Reset").Kind);
            Assert.AreEqual(ODataPathKind.OperationImport, paths.Single(p => p.PathTemplate == "/GetVersion(tag={t})").Kind);
            Assert.AreEqual(ODataPathKind.OperationImport, paths.Single(p => p.PathTemplate == "/Rebuild").Kind);
        }

        [TestMethod]
        public async Task GetPaths_InvalidatesCacheOnChangeTokenAndModelChange_AndIsThreadSafe()
        {
            var model1 = CreateSampleEdmModel();
            var model2 = CreateSampleEdmModel();
            using var dataSource = new ReloadableEndpointDataSource(
                [CreateODataEndpoint("odata", "/odata/Products", model1)]);

            var provider = new ODataEndpointPathProvider(model1, dataSource, "odata");
            var settings = new OpenApiConvertSettings();

            var first = provider.GetPaths(model1, settings).ToList();
            Assert.HasCount(1, first);
            Assert.AreEqual("/Products", first[0].PathTemplate);

            dataSource.Update([
                CreateODataEndpoint("odata", "/odata/Products", model1),
                CreateODataEndpoint("odata", "/odata/Categories", model1)
            ]);

            var second = provider.GetPaths(model1, settings).ToList();
            Assert.HasCount(2, second);

            var tasks = Enumerable.Range(0, 16)
                .Select(_ => Task.Run(() => provider.GetPaths(model2, settings).ToList()))
                .ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.IsTrue(results.All(r => r.Count == 2));
        }

        [TestMethod]
        public void CanFilter_AlwaysReturnsTrue()
        {
            var model = CreateSampleEdmModel();
            var endpointDataSource = new TestEndpointDataSource([]);
            var provider = new ODataEndpointPathProvider(model, endpointDataSource, "odata");

            Assert.IsTrue(provider.CanFilter(null!));
            Assert.IsNotNull(model.EntityContainer);
            Assert.IsTrue(provider.CanFilter(model.EntityContainer));
        }

        private static IEdmModel CreateSampleEdmModel()
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<Product>("Products");
            builder.EntitySet<Category>("Categories");
            return builder.GetEdmModel();
        }

        private static EdmModel CreateRichEdmModel()
        {
            var model = new EdmModel();

            var address = new EdmComplexType("Ns", "Address");
            address.AddStructuralProperty("City", EdmPrimitiveTypeKind.String);
            model.AddElement(address);

            var category = new EdmEntityType("Ns", "Category");
            var catId = category.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            category.AddKeys(catId);
            category.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            model.AddElement(category);

            var photo = new EdmEntityType("Ns", "Photo", baseType: null, isAbstract: false, isOpen: false, hasStream: true);
            var photoId = photo.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            photo.AddKeys(photoId);
            photo.AddStructuralProperty("Thumbnail", EdmPrimitiveTypeKind.Stream);
            model.AddElement(photo);

            var product = new EdmEntityType("Ns", "Product");
            var prodId = product.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            product.AddKeys(prodId);
            product.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            product.AddStructuralProperty("Address", new EdmComplexTypeReference(address, isNullable: true));
            var catNav = product.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Category",
                Target = category,
                TargetMultiplicity = EdmMultiplicity.ZeroOrOne
            });
            var photosNav = product.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "RelatedPhotos",
                Target = photo,
                TargetMultiplicity = EdmMultiplicity.Many
            });
            model.AddElement(product);

            var searchFunc = new EdmFunction(
                "Ns",
                "Search",
                new EdmCollectionTypeReference(new EdmCollectionType(new EdmEntityTypeReference(product, false))),
                isBound: true,
                entitySetPathExpression: null,
                isComposable: false);
            searchFunc.AddParameter("bindingParameter", new EdmCollectionTypeReference(new EdmCollectionType(new EdmEntityTypeReference(product, false))));
            searchFunc.AddParameter("query", EdmCoreModel.Instance.GetString(false));
            model.AddElement(searchFunc);

            var container = new EdmEntityContainer("Ns", "Container");
            var productsSet = container.AddEntitySet("Products", product);
            var categoriesSet = container.AddEntitySet("Categories", category);
            var photosSet = container.AddEntitySet("Photos", photo);
            productsSet.AddNavigationTarget(catNav, categoriesSet);
            productsSet.AddNavigationTarget(photosNav, photosSet);
            model.AddElement(container);

            return model;
        }

        private static List<Endpoint> CreateSampleODataEndpoints(string prefix, IEdmModel model) =>
            [
                CreateODataEndpointWithMethod(prefix, $"/{prefix}/Products", "GET", model),
                CreateODataEndpointWithMethod(prefix, $"/{prefix}/Products({{key}})", "GET", model),
                CreateODataEndpointWithMethod(prefix, $"/{prefix}/Products({{key}})", "PUT", model),
                CreateODataEndpointWithMethod(prefix, $"/{prefix}/Categories", "GET", model)
            ];

        private static RouteEndpoint CreateODataEndpoint(string prefix, string path, IEdmModel model) =>
            CreateODataEndpointWithMethod(prefix, path, "GET", model);

        private static RouteEndpoint CreateODataEndpointWithMethod(string prefix, string rawText, string httpMethod, IEdmModel model)
        {
            var trimmed = rawText.AsSpan().Trim('/');
            var lastSlash = trimmed.LastIndexOf('/');
            var lastSegment = lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
            var parenIndex = lastSegment.IndexOf('(');
            var entitySetName = (parenIndex >= 0 ? lastSegment[..parenIndex] : lastSegment).ToString();
            var entitySet = model.EntityContainer.EntitySets()
                .FirstOrDefault(es => string.Equals(es.Name, entitySetName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Entity set '{entitySetName}' not found.");

            var template = rawText.Contains("({key})", StringComparison.Ordinal)
                ? new ODataPathTemplate(
                    new EntitySetSegmentTemplate(entitySet),
                    new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, entitySet.EntityType, entitySet))
                : new ODataPathTemplate(new EntitySetSegmentTemplate(entitySet));

            return CreateEndpointFromTemplate(prefix, rawText, httpMethod, model, template);
        }

        private static RouteEndpoint CreateEndpointFromTemplate(
            string prefix,
            string rawText,
            string httpMethod,
            IEdmModel model,
            ODataPathTemplate template)
        {
            var routePattern = RoutePatternFactory.Parse(rawText);
            var metadataCollection = new EndpointMetadataCollection(
                new HttpMethodMetadata([httpMethod]),
                new TestODataRoutingMetadata(prefix, model, template));

            return new RouteEndpoint(
                _ => throw new NotImplementedException(),
                routePattern,
                0,
                metadataCollection,
                "Test");
        }

        private sealed class Product
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public decimal Price { get; set; }
        }

        private sealed class Category
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
        }

        private sealed class TestEndpointDataSource(List<Endpoint> endpoints) : EndpointDataSource
        {
            private readonly List<Endpoint> endpointsValue = endpoints;

            public override IChangeToken GetChangeToken() => new NullChangeToken();

            public override IReadOnlyList<Endpoint> Endpoints => this.endpointsValue;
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

        private sealed class NullChangeToken : IChangeToken
        {
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => new NullDisposable();
        }

        private sealed class NullDisposable : IDisposable
        {
            public void Dispose() { }
        }

        private sealed class TestODataRoutingMetadata(string prefix, IEdmModel model, ODataPathTemplate template) : IODataRoutingMetadata
        {
            public string Prefix { get; } = prefix;
            public IEdmModel Model { get; } = model;
            public ODataPathTemplate Template { get; } = template;
            public bool IsConventional => true;
        }
    }
}

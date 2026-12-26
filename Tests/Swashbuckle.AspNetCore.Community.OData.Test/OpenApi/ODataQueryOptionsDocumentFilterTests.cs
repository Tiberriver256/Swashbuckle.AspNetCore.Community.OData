// -----------------------------------------------------------------------------
// <copyright file="ODataQueryOptionsDocumentFilterTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Routing;
using Microsoft.AspNetCore.OData.Routing.Template;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.OData.Edm;
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;
using Swashbuckle.AspNetCore.Community.OData.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.Community.OData.Tests.SwaggerODataGenerator;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.OpenApi
{
    [TestClass]
    public class ODataQueryOptionsDocumentFilterTests
    {
        [TestMethod]
        public void Apply_AddsODataQueryParameters_ToCollectionEndpoints()
        {
            var filter = new ODataQueryOptionsDocumentFilter();
            var document = CreateTestDocument();
            var context = new DocumentFilterContext([], null, null);

            filter.Apply(document, context);

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);

            AssertHasParameter(getOperation, "$filter");
            AssertHasParameter(getOperation, "$select");
            AssertHasParameter(getOperation, "$expand");
            AssertHasParameter(getOperation, "$orderby");
            AssertHasParameter(getOperation, "$top");
            AssertHasParameter(getOperation, "$skip");
            AssertHasParameter(getOperation, "$count");
            AssertHasParameter(getOperation, "$format");
        }

        [TestMethod]
        public void Apply_DoesNotAddParameters_ToNonCollectionEndpoints()
        {
            var filter = new ODataQueryOptionsDocumentFilter();
            var document = CreateTestDocument();
            document.Paths["/"] = CreateGetPathItem();
            document.Paths["/$metadata"] = CreateGetPathItem();
            document.Paths["/Products/$count"] = CreateGetPathItem();
            document.Paths["/Products(1)/Name"] = CreateGetPathItem();
            document.Paths["/Products/{key}"] = CreateGetPathItem();
            document.Paths["/Products/{key}/$value"] = CreateGetPathItem();
            document.Paths["/Products(1)/Category/$ref"] = CreateGetPathItem();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            foreach (var nonCollectionPath in new[]
            {
                "/Products({key})",
                "/",
                "/$metadata",
                "/Products/$count",
                "/Products(1)/Name",
                "/Products/{key}",
                "/Products/{key}/$value",
                "/Products(1)/Category/$ref"
            })
            {
                var getOperation = GetRequiredOperation(document, nonCollectionPath, HttpMethod.Get);
                AssertDoesNotHaveParameter(getOperation, "$filter");
                AssertDoesNotHaveParameter(getOperation, "$top");
                AssertDoesNotHaveParameter(getOperation, "$skip");
            }
        }

        [TestMethod]
        public void Apply_WithNullPaths_DoesNotThrow()
        {
            var filter = new ODataQueryOptionsDocumentFilter();
            var document = new OpenApiDocument { Info = new OpenApiInfo { Title = "Empty", Version = "v1" }, Paths = null! };

            filter.Apply(document, new DocumentFilterContext([], null, null));

            Assert.IsNull(document.Paths);
        }

        [TestMethod]
        public void Apply_ClampsTopBounds_AndOmitsSchemaDefaultsForZero400TryItOut()
        {
            var overSettings = new ODataQueryOptionsSettings { MaxTop = 20, DefaultTop = 500 };
            var doc1 = CreateTestDocument();
            new ODataQueryOptionsDocumentFilter(overSettings).Apply(doc1, new DocumentFilterContext([], null, null));
            var topParam1 = GetSingleParameter(GetRequiredOperation(doc1, "/Products", HttpMethod.Get), "$top");
            var top1 = GetRequiredSchema(topParam1);
            Assert.AreEqual("20", top1.Maximum);
            Assert.AreEqual("0", top1.Minimum);
            Assert.IsNull(top1.Default);
            Assert.IsNull(topParam1.Example);

            var skipParam1 = GetSingleParameter(GetRequiredOperation(doc1, "/Products", HttpMethod.Get), "$skip");
            var skip1 = GetRequiredSchema(skipParam1);
            Assert.AreEqual("0", skip1.Minimum);
            Assert.IsNull(skip1.Default);
            Assert.IsNull(skipParam1.Example);

            var countParam1 = GetSingleParameter(GetRequiredOperation(doc1, "/Products", HttpMethod.Get), "$count");
            Assert.IsNull(countParam1.Example);

            var negativeSettings = new ODataQueryOptionsSettings { MaxTop = -5, DefaultTop = -10 };
            var doc2 = CreateTestDocument();
            new ODataQueryOptionsDocumentFilter(negativeSettings).Apply(doc2, new DocumentFilterContext([], null, null));
            var top2 = GetRequiredSchema(GetSingleParameter(GetRequiredOperation(doc2, "/Products", HttpMethod.Get), "$top"));
            Assert.IsNull(top2.Maximum);
            Assert.IsNull(top2.Default);

            var unboundedSettings = new ODataQueryOptionsSettings { MaxTop = 0, DefaultTop = 25 };
            var doc3 = CreateTestDocument();
            new ODataQueryOptionsDocumentFilter(unboundedSettings).Apply(doc3, new DocumentFilterContext([], null, null));
            var top3 = GetRequiredSchema(GetSingleParameter(GetRequiredOperation(doc3, "/Products", HttpMethod.Get), "$top"));
            Assert.IsNull(top3.Maximum);
            Assert.IsNull(top3.Default);
        }

        [TestMethod]
        public void Apply_WithPaginationEnabled_AnnotatesRefCollectionResponseWithoutMutatingComponentSchema()
        {
            var componentSchema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Original Component Description",
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["value"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.Object } }
                }
            };

            var document = new OpenApiDocument
            {
                Info = new OpenApiInfo { Title = "Ref API", Version = "v1" },
                Components = new OpenApiComponents
                {
                    Schemas = new Dictionary<string, IOpenApiSchema>
                    {
                        ["ProductCollection"] = componentSchema
                    }
                },
                Paths = []
            };

            document.Paths["/Products"] = new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation>
                {
                    [HttpMethod.Get] = new OpenApiOperation
                    {
                        Parameters = [],
                        Responses = new OpenApiResponses
                        {
                            ["200"] = new OpenApiResponse
                            {
                                Description = "Retrieved entities",
                                Content = new Dictionary<string, IOpenApiMediaType>
                                {
                                    ["application/json"] = new OpenApiMediaType
                                    {
                                        Schema = new OpenApiSchemaReference("ProductCollection", document)
                                    }
                                }
                            }
                        }
                    }
                }
            };

            new ODataQueryOptionsDocumentFilter().Apply(document, new DocumentFilterContext([], null, null));

            var response = GetRequiredOperation(document, "/Products", HttpMethod.Get).Responses!["200"]!;
            Assert.IsNotNull(response.Description);
            Assert.Contains("@odata.count", response.Description);
            Assert.AreEqual("Original Component Description", componentSchema.Description);
        }

        [TestMethod]
        public void Apply_WithDisabledSettings_DoesNotAddParameters()
        {
            var settings = new ODataQueryOptionsSettings
            {
                EnableFilter = false,
                EnableSelect = false,
                EnableExpand = false
            };
            var filter = new ODataQueryOptionsDocumentFilter(settings);
            var document = CreateTestDocument();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);

            AssertDoesNotHaveParameter(getOperation, "$filter");
            AssertDoesNotHaveParameter(getOperation, "$select");
            AssertDoesNotHaveParameter(getOperation, "$expand");
        }

        [TestMethod]
        public void Apply_AddsCorrectParameterTypes()
        {
            var filter = new ODataQueryOptionsDocumentFilter();
            var document = CreateTestDocument();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);

            var topParam = GetSingleParameter(getOperation, "$top");
            var topSchema = GetRequiredSchema(topParam);
            Assert.AreEqual(JsonSchemaType.Integer, topSchema.Type);
            Assert.AreEqual("int32", topSchema.Format);
            Assert.AreEqual("100", topSchema.Maximum);

            var countParam = GetSingleParameter(getOperation, "$count");
            Assert.AreEqual(JsonSchemaType.Boolean, GetRequiredSchema(countParam).Type);

            var filterParam = GetSingleParameter(getOperation, "$filter");
            Assert.AreEqual(JsonSchemaType.String, GetRequiredSchema(filterParam).Type);
            Assert.AreEqual(ParameterLocation.Query, filterParam.In);
        }

        [TestMethod]
        public void Apply_AddsExamplesToParameters()
        {
            var settings = new ODataQueryOptionsSettings
            {
                FilterExample = "Name eq 'Test'",
                SelectExample = "Name,Price",
                ExpandExample = "Category"
            };
            var filter = new ODataQueryOptionsDocumentFilter(settings);
            var document = CreateTestDocument();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);

            var filterParam = GetSingleParameter(getOperation, "$filter");
            Assert.IsNotNull(filterParam.Example);

            var selectParam = GetSingleParameter(getOperation, "$select");
            Assert.IsNotNull(selectParam.Example);
        }

        [TestMethod]
        public void Apply_DoesNotDuplicateParameters()
        {
            var document = CreateTestDocument();
            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);

            GetRequiredParameters(getOperation).Add(new OpenApiParameter
            {
                Name = "$filter",
                In = ParameterLocation.Query,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            });

            var filter = new ODataQueryOptionsDocumentFilter();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            Assert.ContainsSingle(p => p.Name == "$filter", GetRequiredParameters(getOperation));
        }

        [TestMethod]
        public void Apply_WithSearchEnabled_AddsSearchParameter()
        {
            var settings = new ODataQueryOptionsSettings { EnableSearch = true };
            var filter = new ODataQueryOptionsDocumentFilter(settings);
            var document = CreateTestDocument();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);
            AssertHasParameter(getOperation, "$search");
        }

        [TestMethod]
        public void Apply_WithFormatEnabled_AddsFormatParameter()
        {
            var settings = new ODataQueryOptionsSettings { EnableFormat = true };
            var filter = new ODataQueryOptionsDocumentFilter(settings);
            var document = CreateTestDocument();

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var getOperation = GetRequiredOperation(document, "/Products", HttpMethod.Get);
            var formatParam = GetSingleParameter(getOperation, "$format");
            var formatSchema = GetRequiredSchema(formatParam);
            Assert.IsNotNull(formatSchema.Enum);
            Assert.IsNotEmpty(formatSchema.Enum);
        }

        [TestMethod]
        public void Apply_SkipsNonGetOperations()
        {
            var filter = new ODataQueryOptionsDocumentFilter();
            var document = CreateTestDocument();
            var productsPath = GetRequiredPathItem(document, "/Products");

            var operations = productsPath.Operations;
            Assert.IsNotNull(operations);
            operations[HttpMethod.Post] = new OpenApiOperation
            {
                Summary = "Create Product",
                Parameters = []
            };

            filter.Apply(document, new DocumentFilterContext([], null, null));

            var postOperation = GetRequiredOperation(document, "/Products", HttpMethod.Post);
            Assert.DoesNotContain(p => p.Name?.StartsWith('$') == true, GetRequiredParameters(postOperation));
        }

        [TestMethod]
        public void Settings_DefaultValues_AreCorrect()
        {
            var settings = new ODataQueryOptionsSettings();

            Assert.IsTrue(settings.EnableFilter);
            Assert.IsTrue(settings.EnableSelect);
            Assert.IsTrue(settings.EnableExpand);
            Assert.IsTrue(settings.EnableOrderBy);
            Assert.IsTrue(settings.EnableTop);
            Assert.IsTrue(settings.EnableSkip);
            Assert.IsTrue(settings.EnableCount);
            Assert.IsFalse(settings.EnableSearch);
            Assert.IsTrue(settings.EnableFormat);
            Assert.IsTrue(settings.EnablePagination);
            Assert.IsTrue(settings.DeriveExamplesFromEdm);
            Assert.AreEqual(100, settings.MaxTop);
            Assert.AreEqual(50, settings.DefaultTop);
            Assert.IsNull(settings.FilterExample);
            Assert.IsNull(settings.SelectExample);
            Assert.IsNull(settings.ExpandExample);
            Assert.IsNull(settings.OrderByExample);
        }

        [TestMethod]
        public void Apply_WithDefaultSettings_DoesNotStampFakeExamplesOrPreFillValues()
        {
            var document = CreateTestDocument();
            new ODataQueryOptionsDocumentFilter().Apply(document, new DocumentFilterContext([], null, null));

            var getOp = GetRequiredOperation(document, "/Products", HttpMethod.Get);
            foreach (var name in new[] { "$filter", "$select", "$expand", "$orderby", "$top", "$skip", "$count", "$format" })
            {
                var param = GetSingleParameter(getOp, name);
                Assert.IsNull(param.Example, $"Parameter '{name}' must not have a pre-filled Example by default.");
                Assert.IsNull(param.Schema?.Default, $"Parameter '{name}' must not have a Schema.Default by default.");
                Assert.IsNotNull(param.Description);
                Assert.DoesNotContain("John", param.Description);
                Assert.DoesNotContain("Orders", param.Description);
            }
        }

        [TestMethod]
        public void Apply_DerivesRealisticEntityExamplesFromEdm_ForStringNumericBoolAndNavigationEntities()
        {
            var model = new EdmModel();

            var category = new EdmEntityType("Shop", "Category");
            var catId = category.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            category.AddKeys(catId);
            category.AddStructuralProperty("Title", EdmPrimitiveTypeKind.String);
            model.AddElement(category);

            var product = new EdmEntityType("Shop", "Product");
            var prodId = product.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            product.AddKeys(prodId);
            product.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            product.AddStructuralProperty("Price", EdmPrimitiveTypeKind.Decimal);
            var categoryNav = product.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Category",
                Target = category,
                TargetMultiplicity = EdmMultiplicity.ZeroOrOne
            });
            model.AddElement(product);

            var metric = new EdmEntityType("Shop", "Metric");
            var metricId = metric.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            metric.AddKeys(metricId);
            metric.AddStructuralProperty("Score", EdmPrimitiveTypeKind.Double);
            model.AddElement(metric);

            var toggle = new EdmEntityType("Shop", "FeatureToggle");
            var toggleId = toggle.AddStructuralProperty("Key", EdmPrimitiveTypeKind.Guid);
            toggle.AddKeys(toggleId);
            toggle.AddStructuralProperty("IsEnabled", EdmPrimitiveTypeKind.Boolean);
            model.AddElement(toggle);

            var container = new EdmEntityContainer("Shop", "Container");
            var productsSet = container.AddEntitySet("Products", product);
            var categoriesSet = container.AddEntitySet("Categories", category);
            container.AddEntitySet("Metrics", metric);
            container.AddEntitySet("FeatureToggles", toggle);
            productsSet.AddNavigationTarget(categoryNav, categoriesSet);
            model.AddElement(container);

            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "Shop", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = new ServiceCollection().BuildServiceProvider();
            var document = new EnhancedSwaggerODataGenerator(Options.Create(options), sp).GetSwagger("v1");

            var productsOp = GetRequiredOperation(document, "/Products", HttpMethod.Get);
            Assert.Contains("Id,Name,Price", GetRequiredDescription(GetSingleParameter(productsOp, "$select")));
            Assert.Contains("Category", GetRequiredDescription(GetSingleParameter(productsOp, "$expand")));
            Assert.Contains("Name asc", GetRequiredDescription(GetSingleParameter(productsOp, "$orderby")));
            Assert.Contains("Name eq 'sample'", GetRequiredDescription(GetSingleParameter(productsOp, "$filter")));
            Assert.IsNull(GetSingleParameter(productsOp, "$filter").Example);

            var metricsOp = GetRequiredOperation(document, "/Metrics", HttpMethod.Get);
            Assert.Contains("gt 0", GetRequiredDescription(GetSingleParameter(metricsOp, "$filter")));
            Assert.AreEqual("Expand related entities.", GetSingleParameter(metricsOp, "$expand").Description);

            var togglesOp = GetRequiredOperation(document, "/FeatureToggles", HttpMethod.Get);
            Assert.Contains("IsEnabled eq true", GetRequiredDescription(GetSingleParameter(togglesOp, "$filter")));

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(document);
        }

        [TestMethod]
        public void Apply_DerivesEdmExamplesForCollectionNavigationsAndTypeCastPaths()
        {
            var model = new EdmModel();

            var category = new EdmEntityType("Shop", "Category");
            var catId = category.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            category.AddKeys(catId);
            category.AddStructuralProperty("Title", EdmPrimitiveTypeKind.String);
            model.AddElement(category);

            var product = new EdmEntityType("Shop", "Product");
            var prodId = product.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
            product.AddKeys(prodId);
            product.AddStructuralProperty("Sku", EdmPrimitiveTypeKind.String);
            model.AddElement(product);

            var specialProduct = new EdmEntityType("Shop", "SpecialProduct", baseType: product);
            specialProduct.AddStructuralProperty("PromoCode", EdmPrimitiveTypeKind.String);
            model.AddElement(specialProduct);

            var productsNav = category.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Items",
                Target = product,
                TargetMultiplicity = EdmMultiplicity.Many
            });

            var container = new EdmEntityContainer("Shop", "Container");
            var categoriesSet = container.AddEntitySet("Categories", category);
            var productsSet = container.AddEntitySet("Products", product);
            categoriesSet.AddNavigationTarget(productsNav, productsSet);
            model.AddElement(container);

            var categoryKey = new KeySegmentTemplate(new Dictionary<string, string> { ["Id"] = "{key}" }, category, categoriesSet);
            var endpoints = new List<Endpoint>
            {
                CreateRouteEndpoint("odata", "/odata/Categories({key})/Items", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(categoriesSet), categoryKey, new NavigationSegmentTemplate(productsNav, productsSet))),
                CreateRouteEndpoint("odata", "/odata/Products/Shop.SpecialProduct", model,
                    new ODataPathTemplate(new EntitySetSegmentTemplate(productsSet), new CastSegmentTemplate(specialProduct, product, productsSet)))
            };

            var services = new ServiceCollection();
            services.AddSingleton<EndpointDataSource>(new SimpleEndpointDataSource(endpoints));
            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v1"] = ("odata", new OpenApiInfo { Title = "Nav API", Version = "v1" });
            options.EdmModels["odata"] = model;

            using var sp = services.BuildServiceProvider();
            var document = new EnhancedSwaggerODataGenerator(Options.Create(options), sp).GetSwagger("v1");

            var navOp = GetRequiredOperation(document, "/Categories({key})/Items", HttpMethod.Get);
            Assert.Contains("Sku eq 'sample'", GetRequiredDescription(GetSingleParameter(navOp, "$filter")));
            Assert.Contains("Id,Sku", GetRequiredDescription(GetSingleParameter(navOp, "$select")));

            var castOp = GetRequiredOperation(document, "/Products/Shop.SpecialProduct", HttpMethod.Get);
            Assert.Contains("PromoCode", GetRequiredDescription(GetSingleParameter(castOp, "$select")));

            EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(document);
        }

        private static OpenApiPathItem CreateGetPathItem() => new()
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new OpenApiOperation
                {
                    Parameters = [],
                    Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse { Description = "Success" }
                    }
                }
            }
        };

        private static OpenApiDocument CreateTestDocument() => new()
        {
            Info = new OpenApiInfo { Title = "Test API", Version = "v1" },
            Paths = new OpenApiPaths
            {
                ["/Products"] = new OpenApiPathItem
                {
                    Operations = new Dictionary<HttpMethod, OpenApiOperation>
                    {
                        [HttpMethod.Get] = new OpenApiOperation
                        {
                            Summary = "Get Products",
                            Parameters = [],
                            Responses = new OpenApiResponses
                            {
                                ["200"] = new OpenApiResponse
                                {
                                    Description = "Success",
                                    Content = new Dictionary<string, IOpenApiMediaType>
                                    {
                                        ["application/json"] = new OpenApiMediaType
                                        {
                                            Schema = new OpenApiSchema
                                            {
                                                Type = JsonSchemaType.Array,
                                                Items = new OpenApiSchema { Type = JsonSchemaType.Object }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                ["/Products({key})"] = CreateGetPathItem()
            }
        };

        private static IOpenApiPathItem GetRequiredPathItem(OpenApiDocument document, string path)
        {
            Assert.IsTrue(document.Paths.TryGetValue(path, out var pathItem));
            Assert.IsNotNull(pathItem);
            return pathItem;
        }

        private static OpenApiOperation GetRequiredOperation(OpenApiDocument document, string path, HttpMethod method)
        {
            var pathItem = GetRequiredPathItem(document, path);
            var operations = pathItem.Operations;
            Assert.IsNotNull(operations);
            Assert.IsTrue(operations.TryGetValue(method, out var operation));
            Assert.IsNotNull(operation);
            return operation;
        }

        private static IList<IOpenApiParameter> GetRequiredParameters(OpenApiOperation operation)
        {
            Assert.IsNotNull(operation.Parameters);
            return operation.Parameters;
        }

        private static IOpenApiSchema GetRequiredSchema(IOpenApiParameter parameter)
        {
            Assert.IsNotNull(parameter.Schema);
            return parameter.Schema;
        }

        private static string GetRequiredDescription(IOpenApiParameter parameter)
        {
            Assert.IsNotNull(parameter.Description);
            return parameter.Description;
        }

        private static void AssertHasParameter(OpenApiOperation operation, string parameterName) =>
            Assert.Contains(p => p.Name == parameterName, GetRequiredParameters(operation), $"Expected parameter '{parameterName}' to be present.");

        private static void AssertDoesNotHaveParameter(OpenApiOperation operation, string parameterName) =>
            Assert.DoesNotContain(p => p.Name == parameterName, GetRequiredParameters(operation), $"Expected parameter '{parameterName}' to be absent.");

        private static IOpenApiParameter GetSingleParameter(OpenApiOperation operation, string parameterName) =>
            Assert.ContainsSingle(p => p.Name == parameterName, GetRequiredParameters(operation), $"Expected exactly one '{parameterName}' parameter.");

        private static RouteEndpoint CreateRouteEndpoint(string prefix, string rawText, IEdmModel model, ODataPathTemplate template) =>
            new(
                _ => Task.CompletedTask,
                RoutePatternFactory.Parse(rawText),
                0,
                new EndpointMetadataCollection(
                    new HttpMethodMetadata(["GET"]),
                    new SimpleRoutingMetadata(prefix, model, template)),
                rawText);

        private sealed class SimpleEndpointDataSource(IReadOnlyList<Endpoint> endpoints) : EndpointDataSource
        {
            public override IReadOnlyList<Endpoint> Endpoints { get; } = endpoints;
            public override IChangeToken GetChangeToken() => SimpleNullChangeToken.Instance;
        }

        private sealed class SimpleNullChangeToken : IChangeToken
        {
            public static readonly SimpleNullChangeToken Instance = new();
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public System.IDisposable RegisterChangeCallback(System.Action<object?> callback, object? state) => SimpleNullDisposable.Instance;
        }

        private sealed class SimpleNullDisposable : System.IDisposable
        {
            public static readonly SimpleNullDisposable Instance = new();
            public void Dispose() { }
        }

        private sealed class SimpleRoutingMetadata(string prefix, IEdmModel model, ODataPathTemplate template) : IODataRoutingMetadata
        {
            public string Prefix { get; } = prefix;
            public IEdmModel Model { get; } = model;
            public ODataPathTemplate Template { get; } = template;
            public bool IsConventional => true;
        }
    }
}

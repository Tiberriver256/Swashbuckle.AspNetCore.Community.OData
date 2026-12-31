// -----------------------------------------------------------------------------
// <copyright file="OpenApiPropertyAndModelBasedTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData;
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
using Swashbuckle.AspNetCore.Swagger;

namespace Swashbuckle.AspNetCore.Community.OData.Tests.SwaggerODataGenerator
{
    [TestClass]
    public class OpenApiPropertyAndModelBasedTests
    {
        [TestMethod]
        public void PropertyBased_RandomEdmModelsAndOptions_AlwaysProduceValidOpenApi30And31Invariants()
        {
            var rng = new Random(20260417);
            var prefixes = new[] { string.Empty, "odata", "/api/v2/", " /v3/sub/ " };
            var hosts = new string?[] { null, "https://api.example.com", "localhost:8080", "http://127.0.0.1:5000" };
            var basePaths = new string?[] { null, string.Empty, "/app/", "sub/base" };

            for (var seed = 0; seed < 25; seed++)
            {
                var (model, singletonNames) = GenerateRandomEdmModel(rng, seed);
                var routePrefix = prefixes[rng.Next(prefixes.Length)];
                var host = hosts[rng.Next(hosts.Length)];
                var basePath = basePaths[rng.Next(basePaths.Length)];
                var generateAdditional = rng.Next(2) == 0;
                var maxTop = rng.Next(-10, 200);
                var defaultTop = rng.Next(-10, 250);

                var options = new SwaggerODataGeneratorOptions
                {
                    GenerateAdditionalODataPaths = generateAdditional,
                    EnableDocumentCaching = rng.Next(2) == 0,
                    QueryOptionsSettings = new ODataQueryOptionsSettings
                    {
                        EnableFilter = rng.Next(2) == 0,
                        EnableSelect = rng.Next(2) == 0,
                        EnableExpand = rng.Next(2) == 0,
                        EnableOrderBy = rng.Next(2) == 0,
                        EnableTop = true,
                        MaxTop = maxTop,
                        DefaultTop = defaultTop,
                        EnableFormat = rng.Next(2) == 0,
                        EnablePagination = rng.Next(2) == 0
                    }
                };
                options.SwaggerDocs["doc"] = (routePrefix, new OpenApiInfo { Title = $"PBT-{seed}", Version = "1.0" });
                options.EdmModels[routePrefix] = model;

                using var sp = new ServiceCollection().BuildServiceProvider();
                var generator = new EnhancedSwaggerODataGenerator(Options.Create(options), sp);

                var doc = generator.GetSwagger("doc", host, basePath);

                EnhancedSwaggerODataGeneratorTests.AssertValidOpenApiDocument(doc);
                AssertServerUrlInvariant(doc);
                AssertOperationIdUniquenessInvariant(doc);
                AssertPathParametersCompleteInvariant(doc);
                AssertSingletonAndTopInvariants(doc, singletonNames);
            }
        }

        [TestMethod]
        public async Task ModelBased_StatefulCacheAndChangeTokenTransitions_AlwaysMatchReferenceState()
        {
            var rng = new Random(991122);
            var model = CreateMultiEntityModel();
            var entitySets = model.EntityContainer.EntitySets().ToList();
            using var dataSource = new StatefulEndpointDataSource([]);

            var services = new ServiceCollection();
            services.AddSingleton<EndpointDataSource>(dataSource);
            services.Configure<ODataOptions>(opt => opt.AddRouteComponents("odata", model));
            services.AddEnhancedSwaggerGenOData(opt => opt.SwaggerDoc("v1", "odata", new OpenApiInfo { Title = "MBT", Version = "v1" }));

            using var provider = services.BuildServiceProvider();
            var referenceActiveSets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var step = 0; step < 30; step++)
            {
                var action = rng.Next(4);
                if (action == 0)
                {
                    var chosen = entitySets[rng.Next(entitySets.Count)];
                    referenceActiveSets.Add(chosen.Name);
                    dataSource.ReplaceEndpoints(BuildEndpoints(model, referenceActiveSets));
                }
                else if (action == 1 && referenceActiveSets.Count > 0)
                {
                    var toRemove = referenceActiveSets.ElementAt(rng.Next(referenceActiveSets.Count));
                    referenceActiveSets.Remove(toRemove);
                    dataSource.ReplaceEndpoints(BuildEndpoints(model, referenceActiveSets));
                }
                else if (action == 2)
                {
                    // Read concurrently without mutation; all readers must observe identical cached instance.
                    var docs = await Task.WhenAll(Enumerable.Range(0, 6)
                        .Select(_ => Task.Run(() => provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"))));

                    for (var i = 1; i < docs.Length; i++)
                    {
                        Assert.AreSame(docs[0], docs[i]);
                    }
                }

                var doc = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

                foreach (var entitySet in entitySets)
                {
                    var expectedPath = $"/{entitySet.Name}";
                    if (referenceActiveSets.Contains(entitySet.Name))
                    {
                        Assert.Contains(expectedPath, doc.Paths.Keys, $"Step {step}: expected {expectedPath}");
                    }
                    else
                    {
                        Assert.DoesNotContain(expectedPath, doc.Paths.Keys, $"Step {step}: unexpected {expectedPath}");
                    }
                }
            }
        }

        private static void AssertServerUrlInvariant(OpenApiDocument doc)
        {
            Assert.IsNotNull(doc.Servers);
            Assert.IsNotEmpty(doc.Servers);
            var url = doc.Servers[0].Url;
            Assert.IsFalse(string.IsNullOrWhiteSpace(url));
            Assert.IsFalse(url.StartsWith("//", StringComparison.Ordinal), $"Invalid double-slash server URL: {url}");
        }

        private static void AssertOperationIdUniquenessInvariant(OpenApiDocument doc)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pathItem in doc.Paths.Values)
            {
                if (pathItem?.Operations == null)
                {
                    continue;
                }

                foreach (var op in pathItem.Operations.Values)
                {
                    if (!string.IsNullOrEmpty(op?.OperationId))
                    {
                        Assert.IsTrue(seen.Add(op.OperationId), $"Duplicate operationId detected: {op.OperationId}");
                    }
                }
            }
        }

        private static void AssertPathParametersCompleteInvariant(OpenApiDocument doc)
        {
            foreach (var (pathTemplate, pathItem) in doc.Paths)
            {
                if (pathItem?.Operations == null)
                {
                    continue;
                }

                var templateParams = ExtractTemplateVars(pathTemplate);
                if (templateParams.Count == 0)
                {
                    continue;
                }

                var pathLevelParams = new HashSet<string>(
                    (pathItem.Parameters ?? []).Where(p => p.In == ParameterLocation.Path && p.Required && p.Name != null).Select(p => p.Name!),
                    StringComparer.Ordinal);

                foreach (var (method, op) in pathItem.Operations)
                {
                    var opParams = new HashSet<string>(
                        (op.Parameters ?? []).Where(p => p.In == ParameterLocation.Path && p.Required && p.Name != null).Select(p => p.Name!),
                        StringComparer.Ordinal);

                    foreach (var requiredVar in templateParams)
                    {
                        Assert.IsTrue(
                            pathLevelParams.Contains(requiredVar) || opParams.Contains(requiredVar),
                            $"Missing required path parameter '{requiredVar}' on {method} {pathTemplate}");
                    }
                }
            }
        }

        private static void AssertSingletonAndTopInvariants(OpenApiDocument doc, HashSet<string> singletonNames)
        {
            foreach (var (path, pathItem) in doc.Paths)
            {
                if (pathItem?.Operations == null || !pathItem.Operations.TryGetValue(HttpMethod.Get, out var getOp) || getOp?.Parameters == null)
                {
                    continue;
                }

                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 1 && singletonNames.Contains(segments[0]))
                {
                    Assert.DoesNotContain(p => p.Name == "$filter", getOp.Parameters, $"Singleton {path} must not have $filter");
                    Assert.DoesNotContain(p => p.Name == "$top", getOp.Parameters, $"Singleton {path} must not have $top");
                }

                var topParam = getOp.Parameters.FirstOrDefault(p => p.Name == "$top");
                if (topParam?.Schema is OpenApiSchema topSchema)
                {
                    var defVal = topSchema.Default?.GetValue<int>() ?? 0;
                    Assert.IsGreaterThanOrEqualTo(0, defVal, $"Negative $top default on {path}");
                    if (!string.IsNullOrEmpty(topSchema.Maximum))
                    {
                        var maxVal = int.Parse(topSchema.Maximum, CultureInfo.InvariantCulture);
                        Assert.IsLessThanOrEqualTo(maxVal, defVal, $"$top default {defVal} exceeded max {maxVal} on {path}");
                    }
                }
            }
        }

        private static List<string> ExtractTemplateVars(string pathTemplate)
        {
            var vars = new List<string>();
            var i = 0;
            while (i < pathTemplate.Length)
            {
                var open = pathTemplate.IndexOf('{', i);
                if (open < 0)
                {
                    break;
                }

                var close = pathTemplate.IndexOf('}', open + 1);
                if (close < 0)
                {
                    break;
                }

                vars.Add(pathTemplate[(open + 1)..close]);
                i = close + 1;
            }

            return vars;
        }

        private static (IEdmModel Model, HashSet<string> SingletonNames) GenerateRandomEdmModel(Random rng, int seed)
        {
            var model = new EdmModel();
            var ns = $"Pbt{seed}";

            var enumType = new EdmEnumType(ns, "Kind");
            enumType.AddMember("Alpha", new EdmEnumMemberValue(0));
            enumType.AddMember("Beta", new EdmEnumMemberValue(1));
            model.AddElement(enumType);

            var complexType = new EdmComplexType(ns, "Details");
            complexType.AddStructuralProperty("Note", EdmPrimitiveTypeKind.String);
            if (rng.Next(2) == 0)
            {
                complexType.AddStructuralProperty("Nested", new EdmComplexTypeReference(complexType, isNullable: true));
            }

            model.AddElement(complexType);

            var entityTypes = new List<EdmEntityType>();
            var entityCount = rng.Next(2, 5);
            for (var i = 0; i < entityCount; i++)
            {
                var hasStream = rng.Next(3) == 0;
                var entity = new EdmEntityType(ns, $"Entity{i}", baseType: null, isAbstract: false, isOpen: false, hasStream: hasStream);
                var key1 = entity.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
                if (rng.Next(3) == 0)
                {
                    var key2 = entity.AddStructuralProperty("Part", EdmPrimitiveTypeKind.String);
                    entity.AddKeys(key1, key2);
                }
                else
                {
                    entity.AddKeys(key1);
                }

                entity.AddStructuralProperty("Label", EdmPrimitiveTypeKind.String, isNullable: rng.Next(2) == 0);
                if (rng.Next(2) == 0)
                {
                    entity.AddStructuralProperty("Kind", new EdmEnumTypeReference(enumType, isNullable: rng.Next(2) == 0));
                }

                if (rng.Next(2) == 0)
                {
                    entity.AddStructuralProperty("Details", new EdmComplexTypeReference(complexType, isNullable: rng.Next(2) == 0));
                }

                if (hasStream && rng.Next(2) == 0)
                {
                    entity.AddStructuralProperty("Preview", EdmPrimitiveTypeKind.Stream);
                }

                model.AddElement(entity);
                entityTypes.Add(entity);
            }

            // Optional derived entity type
            var derived = new EdmEntityType(ns, "DerivedEntity0", baseType: entityTypes[0], isAbstract: false, isOpen: false, hasStream: entityTypes[0].HasStream);
            derived.AddStructuralProperty("Extra", EdmPrimitiveTypeKind.String);
            model.AddElement(derived);

            // Wire a navigation property between entity 0 and entity 1
            var nav = entityTypes[0].AddUnidirectionalNavigation(new EdmNavigationPropertyInfo
            {
                Name = "Related",
                Target = entityTypes[1],
                TargetMultiplicity = rng.Next(2) == 0 ? EdmMultiplicity.Many : EdmMultiplicity.ZeroOrOne
            });

            var container = new EdmEntityContainer(ns, "Container");
            var sets = new List<EdmEntitySet>(entityTypes.Count);
            for (var i = 0; i < entityTypes.Count; i++)
            {
                sets.Add(container.AddEntitySet($"Set{i}", entityTypes[i]));
            }

            sets[0].AddNavigationTarget(nav, sets[1]);

            // Shared entity type across second set
            if (rng.Next(2) == 0)
            {
                container.AddEntitySet("SharedSet0", entityTypes[0]);
            }

            if (rng.Next(2) == 0)
            {
                container.AddEntitySet("DerivedSet", derived);
            }

            var singletonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (rng.Next(2) == 0)
            {
                var singletonEntity = entityTypes[rng.Next(entityTypes.Count)];
                container.AddSingleton("Current", singletonEntity);
                singletonNames.Add("Current");
            }

            model.AddElement(container);
            return (model, singletonNames);
        }

        private static EdmModel CreateMultiEntityModel()
        {
            var model = new EdmModel();
            var container = new EdmEntityContainer("Mbt", "Container");
            foreach (var name in new[] { "Alpha", "Beta", "Gamma", "Delta" })
            {
                var entity = new EdmEntityType("Mbt", name);
                var id = entity.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32);
                entity.AddKeys(id);
                model.AddElement(entity);
                container.AddEntitySet($"{name}s", entity);
            }

            model.AddElement(container);
            return model;
        }

        private static List<Endpoint> BuildEndpoints(EdmModel model, HashSet<string> activeSets)
        {
            var list = new List<Endpoint>();
            foreach (var name in activeSets)
            {
                var set = model.EntityContainer.FindEntitySet(name);
                var raw = $"/odata/{name}";
                list.Add(new RouteEndpoint(
                    _ => Task.CompletedTask,
                    RoutePatternFactory.Parse(raw),
                    0,
                    new EndpointMetadataCollection(
                        new HttpMethodMetadata(["GET"]),
                        new TestRoutingMetadata("odata", model, new ODataPathTemplate(new EntitySetSegmentTemplate(set)))),
                    raw));
            }

            return list;
        }

        private sealed class StatefulEndpointDataSource(List<Endpoint> initialEndpoints) : EndpointDataSource, IDisposable
        {
            private CancellationTokenSource cts = new();
            private IReadOnlyList<Endpoint> endpointsValue = initialEndpoints;

            public override IChangeToken GetChangeToken() => new CancellationChangeToken(this.cts.Token);

            public override IReadOnlyList<Endpoint> Endpoints => this.endpointsValue;

            public void ReplaceEndpoints(List<Endpoint> updated)
            {
                var previous = this.cts;
                this.endpointsValue = updated;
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
    }
}

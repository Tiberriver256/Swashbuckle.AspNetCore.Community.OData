using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Swashbuckle.AspNetCore.Community.OData.DependencyInjection.Tests
{
    [TestClass]
    public class SwaggerODataGeneratorTests
    {
        [TestMethod]
        public void GetSwagger_GeneratesSwaggerDocument_ForApiDescriptionsWithMatchingGroupName()
        {
            var swaggerGeneratorODataOptions = new SwaggerODataGeneratorOptions();
            swaggerGeneratorODataOptions.SwaggerDocs.Add(
                "v1",
                ("odata", new OpenApiInfo { Version = "V1", Title = "Test API" })
            );
            swaggerGeneratorODataOptions.EdmModels.Add("odata", GetFakeEdmModel());

            var subject = new SwaggerODataGenerator(
                options: Options.Create(swaggerGeneratorODataOptions)
            );

            var document = subject.GetSwagger("v1");

            Assert.AreEqual("V1", document.Info.Version);
            Assert.AreEqual("Test API", document.Info.Title);
            Assert.Contains("/People", document.Paths.Keys);
            Assert.Contains("/People({Id})", document.Paths.Keys);
            Assert.IsNotNull(document.Servers);
            Assert.AreEqual("/odata", document.Servers[0].Url);
        }

        [TestMethod]
        public async Task GetSwagger_NormalizesServerUrlsAndHonorsHostAndBasePath()
        {
            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v2"] = ("/api/v2/", new OpenApiInfo { Version = "v2", Title = "API v2" });
            options.SwaggerDocs["root"] = (string.Empty, new OpenApiInfo { Version = "v1", Title = "Root API" });
            options.EdmModels["api/v2"] = GetFakeEdmModel();
            options.EdmModels[string.Empty] = GetFakeEdmModel();

            var subject = new SwaggerODataGenerator(Options.Create(options));

            var docRelative = subject.GetSwagger("v2");
            Assert.AreEqual("/api/v2", docRelative.Servers![0].Url);

            var docRoot = subject.GetSwagger("root");
            Assert.AreEqual("/", docRoot.Servers![0].Url);

            var docWithBasePath = subject.GetSwagger("v2", host: null, basePath: "/sub/");
            Assert.AreEqual("/sub/api/v2", docWithBasePath.Servers![0].Url);

            var docWithHost = await subject.GetSwaggerAsync("v2", host: "https://api.example.com", basePath: "/sub/");
            Assert.AreEqual("https://api.example.com/sub/api/v2", docWithHost.Servers![0].Url);

            var docWithHostPort = subject.GetSwagger("v2", host: "localhost:5000", basePath: null);
            Assert.AreEqual("https://localhost:5000/api/v2", docWithHostPort.Servers![0].Url);
        }

        [TestMethod]
        public void GetSwagger_WithMediaEntitySingletonAndEntitySet_DoesNotCrash()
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

            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["media"] = ("odata", new OpenApiInfo { Title = "Media API", Version = "v1" });
            options.EdmModels["odata"] = model;

            var subject = new SwaggerODataGenerator(Options.Create(options));
            var document = subject.GetSwagger("media");

            Assert.Contains("/Photos", document.Paths.Keys);
            Assert.Contains("/Photos({Id})/$value", document.Paths.Keys);
            Assert.Contains("/HdPhotos({Id})/$value", document.Paths.Keys);
            Assert.Contains("/ProfilePhoto", document.Paths.Keys);
            Assert.Contains("/ProfilePhoto/Thumbnail", document.Paths.Keys);
            Assert.IsEmpty(document.Validate(ValidationRuleSet.GetDefaultRuleSet()).ToList());
        }

        [TestMethod]
        public void GetSwagger_WithUnknownDocumentOrUnknownEdmRoute_Throws()
        {
            var options = new SwaggerODataGeneratorOptions();
            options.SwaggerDocs["v1"] = ("missing-route", new OpenApiInfo { Title = "API", Version = "v1" });
            options.EdmModels["odata"] = GetFakeEdmModel();

            var subject = new SwaggerODataGenerator(Options.Create(options));

            Assert.Throws<Swashbuckle.AspNetCore.Swagger.UnknownSwaggerDocument>(() => subject.GetSwagger("nonexistent"));
            Assert.Throws<System.InvalidOperationException>(() => subject.GetSwagger("v1"));
        }

        private static IEdmModel GetFakeEdmModel()
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<Person>("People");
            return builder.GetEdmModel();
        }

        private sealed class Person
        {
            public int Id { get; set; }
            public string? Name { get; set; }
        }
    }
}

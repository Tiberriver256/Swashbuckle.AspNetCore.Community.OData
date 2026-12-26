using System;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Community.OData.DependencyInjection;

namespace SimpleOdataApi
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddControllers()
                .AddOData(o => o
                    .AddRouteComponents("odata", GetEdmModel())
                    .AddRouteComponents("v1", GetEdmModelV1())
                    .EnableQueryFeatures(100));

            builder.Services.AddSwaggerGenForOData(options =>
            {
                options.AddDocument(
                    "v1",
                    "odata",
                    new OpenApiInfo
                    {
                        Title = "Weather Forecast OData API (Default)",
                        Version = "v1",
                        Description = "OData API with EDM-derived query examples and controller metadata."
                    });

                options.AddDocument(
                    "v1-internal",
                    "v1",
                    new OpenApiInfo
                    {
                        Title = "Weather Forecast OData API (v1)",
                        Version = "v1",
                        Description = "Versioned OData route with Products and bound functions."
                    });

                options.QueryOptionsSettings.MaxTop = 100;
                options.QueryOptionsSettings.EnableSearch = true;

                var xmlFile = Path.Combine(AppContext.BaseDirectory, "SimpleOdataApi.xml");
                if (File.Exists(xmlFile))
                {
                    options.IncludeXmlComments(xmlFile);
                }
            });

            var app = builder.Build();

            if (app.Environment.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }

            app.UseRouting();
            app.UseAuthorization();

            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "OData API (Default)");
                c.SwaggerEndpoint("/swagger/v1-internal/swagger.json", "OData API (v1)");
                c.EnableDeepLinking();
                c.DisplayRequestDuration();
            });

            app.MapControllers();
            app.Run();
        }

        private static IEdmModel GetEdmModel()
        {
            var builder = new ODataConventionModelBuilder();

            builder.EntityType<WeatherForecast>().HasKey(f => f.Id);

            builder.EntityType<WeatherForecast>()
                .HasDeleteRestrictions()
                .IsDeletable(false)
                .HasDescription("Deletion of weather forecasts is not supported.");

            builder.EntityType<WeatherForecast>()
                .HasUpdateRestrictions()
                .IsUpdatable(true)
                .HasDescription("Updates are allowed.");

            builder.EntityType<WeatherForecast>()
                .HasInsertRestrictions()
                .IsInsertable(true)
                .HasDescription("New forecasts can be added.");

            builder.EntitySet<WeatherForecast>("WeatherForecasts");

            return builder.GetEdmModel();
        }

        private static IEdmModel GetEdmModelV1()
        {
            var builder = new ODataConventionModelBuilder();

            builder.EntityType<WeatherForecast>().HasKey(f => f.Id);
            builder.EntitySet<WeatherForecast>("WeatherForecasts");

            builder.EntityType<Product>().HasKey(p => p.Id);
            builder.EntitySet<Product>("Products");

            var getByTemperature = builder.EntityType<WeatherForecast>().Collection
                .Function("GetByTemperature")
                .ReturnsCollectionFromEntitySet<WeatherForecast>("WeatherForecasts");
            getByTemperature.Parameter<int>("minTemp");
            getByTemperature.Parameter<int>("maxTemp");

            return builder.GetEdmModel();
        }
    }

    public class Product
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public int Stock { get; set; }
    }
}

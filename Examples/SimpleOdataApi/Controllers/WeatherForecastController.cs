using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;

namespace SimpleOdataApi.Controllers
{
    [Route("odata")]
    public class WeatherForecastController() : ODataController
    {
        private static readonly string[] Summaries =
        [
            "Freezing",
            "Bracing",
            "Chilly",
            "Cool",
            "Mild",
            "Warm",
            "Balmy",
            "Hot",
            "Sweltering",
            "Scorching",
        ];

        /// <summary>
        /// Returns weather forecasts with OData query support.
        /// </summary>
        [HttpGet("WeatherForecasts")]
        [EnableQuery(MaxTop = 50)]
        public IEnumerable<WeatherForecast> GetForecasts()
        {
            var rng = Random.Shared;
            return
            [
                .. Enumerable
                    .Range(1, 5)
                    .Select(index => new WeatherForecast
                    {
                        Id = index,
                        Date = DateTime.Now.AddDays(index),
                        TemperatureC = rng.Next(-20, 55),
                        Summary = Summaries[rng.Next(Summaries.Length)],
                    })
            ];
        }

        /// <summary>
        /// Returns one weather forecast by key.
        /// </summary>
        [HttpGet("WeatherForecasts({id})")]
        [EnableQuery]
        public WeatherForecast? GetForecastById(int id)
        {
            var rng = Random.Shared;
            return Enumerable
                .Range(1, 5)
                .Select(index => new WeatherForecast
                {
                    Id = index,
                    Date = DateTime.Now.AddDays(index),
                    TemperatureC = rng.Next(-20, 55),
                    Summary = Summaries[rng.Next(Summaries.Length)],
                })
                .FirstOrDefault(w => w.Id == id);
        }
    }
}

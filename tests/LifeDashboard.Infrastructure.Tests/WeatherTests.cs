using System.Net;
using LifeDashboard.Core.Weather;
using LifeDashboard.Infrastructure.Weather;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class OpenMeteoTests
{
    // 2026-12-08 00:00 Wien = 1796684400 (23:00 UTC am Vortag), utc_offset 3600
    private const string ForecastJson = """
        {"latitude":48.2,"longitude":16.38,"utc_offset_seconds":3600,
         "current":{"time":1796716800,"temperature_2m":3.6,"weather_code":3,"wind_speed_10m":11.2},
         "hourly":{"time":[1796684400,1796688000],"temperature_2m":[2.1,null],"precipitation_probability":[10,75],"precipitation":[0.0,1.4],"weather_code":[3,61]},
         "daily":{"time":[1796684400,1796770800],"weather_code":[61,2],"temperature_2m_max":[6.5,7.0],"temperature_2m_min":[-0.4,1.0],"precipitation_probability_max":[75,20]}}
        """;

    private const string SearchJson = """
        {"results":[{"name":"Wien","latitude":48.20849,"longitude":16.37208,"country":"Österreich","admin1":"Wien"},
                    {"name":"Wien","latitude":44.0,"longitude":-89.0,"country":"Vereinigte Staaten","admin1":"Wisconsin"}]}
        """;

    private static readonly WeatherPlace Vienna = new("Wien", 48.20849, 16.37208, "Österreich");

    [Fact]
    public async Task Reads_current_hours_and_local_days_and_caches_for_a_while()
    {
        var handler = new RoutingHandler().On("api.open-meteo.com/v1/forecast", HttpStatusCode.OK, ForecastJson);
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero));
        var provider = new OpenMeteoWeatherProvider(new HttpClient(handler), clock);

        var forecast = (await provider.GetForecastAsync(Vienna)).Value;

        forecast.TemperatureC.Should().Be(3.6);
        forecast.Code.Should().Be(3);
        forecast.Hours.Should().HaveCount(2);
        forecast.Hours[1].Should().Be(new HourlyWeather(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), 0, 75, 1.4, 61));
        forecast.Days.Select(d => d.Date).Should().Equal(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 9));
        forecast.Days[0].MinC.Should().Be(-0.4);
        handler.Requests[0].RequestUri!.Query.Should().Contain("latitude=48.21&longitude=16.37").And.Contain("timezone=auto");

        await provider.GetForecastAsync(Vienna);
        handler.Requests.Should().HaveCount(1, "15 Minuten zwischengespeichert");
        clock.UtcNow = clock.UtcNow.AddMinutes(16);
        await provider.GetForecastAsync(Vienna);
        handler.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Search_lists_places_with_region_and_reports_outages()
    {
        var handler = new RoutingHandler().On("geocoding-api.open-meteo.com", HttpStatusCode.OK, SearchJson);
        var provider = new OpenMeteoWeatherProvider(new HttpClient(handler), new FixedClock(DateTimeOffset.UnixEpoch));

        var places = (await provider.SearchAsync(" Wien ")).Value;

        places.Select(p => p.Label).Should().Equal("Wien, Österreich", "Wien, Wisconsin, Vereinigte Staaten");
        handler.Requests[0].RequestUri!.Query.Should().Contain("name=Wien&").And.Contain("language=de");
        (await provider.SearchAsync("x")).IsFailure.Should().BeTrue("zu kurz");

        var down = new OpenMeteoWeatherProvider(new HttpClient(new RoutingHandler()), new FixedClock(DateTimeOffset.UnixEpoch));
        (await down.GetForecastAsync(Vienna)).Error.Code.Should().Be("weather.unavailable");
    }
}

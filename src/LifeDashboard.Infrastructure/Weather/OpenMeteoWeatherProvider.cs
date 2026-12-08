using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Weather;

namespace LifeDashboard.Infrastructure.Weather;

/// <summary>
/// Wetter von Open-Meteo (frei, ohne Schlüssel, Server in Europa). Übertragen werden nur die Koordinaten des gewählten Orts
/// bzw. der Suchbegriff der Ortssuche. Vorhersagen werden 15 Minuten je Ort zwischengespeichert.
/// </summary>
public sealed class OpenMeteoWeatherProvider(HttpClient http, IClock clock) : IWeatherProvider
{
    public static readonly Uri ForecastBase = new("https://api.open-meteo.com/v1/forecast");
    public static readonly Uri GeocodingBase = new("https://geocoding-api.open-meteo.com/v1/search");
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(15);

    private readonly Dictionary<(double, double), WeatherForecast> _cache = [];
    private readonly Lock _lock = new();

    public string Name => "Open-Meteo";

    public async Task<Result<WeatherForecast>> GetForecastAsync(WeatherPlace place, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(place);
        var key = (Math.Round(place.Latitude, 2), Math.Round(place.Longitude, 2));
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var cached) && cached.FetchedUtc + CacheFor > clock.UtcNow && cached.Place == place)
            {
                return Result<WeatherForecast>.Success(cached);
            }
        }

        var lat = key.Item1.ToString(CultureInfo.InvariantCulture);
        var lon = key.Item2.ToString(CultureInfo.InvariantCulture);
        var url = $"{ForecastBase}?latitude={lat}&longitude={lon}"
            + "&current=temperature_2m,weather_code,wind_speed_10m"
            + "&hourly=temperature_2m,precipitation_probability,precipitation,weather_code"
            + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
            + "&timezone=auto&timeformat=unixtime&forecast_days=3";
        try
        {
            var response = await http.GetFromJsonAsync<ForecastResponse>(url, cancellationToken).ConfigureAwait(false);
            if (response?.Current is not { } current || response.Hourly is not { } hourly || response.Daily is not { } daily)
            {
                return Result<WeatherForecast>.Failure(new Error("weather.empty", "Keine Wetterdaten erhalten."));
            }

            var offset = TimeSpan.FromSeconds(response.UtcOffsetSeconds);
            var hours = hourly.Time.Select((t, i) => new HourlyWeather(
                DateTimeOffset.FromUnixTimeSeconds(t),
                At(hourly.Temperature, i),
                (int)At(hourly.PrecipitationProbability, i),
                At(hourly.Precipitation, i),
                (int)At(hourly.Code, i))).ToList();
            var days = daily.Time.Select((t, i) => new DailyWeather(
                DateOnly.FromDateTime((DateTimeOffset.FromUnixTimeSeconds(t) + offset).UtcDateTime),
                At(daily.Min, i),
                At(daily.Max, i),
                (int)At(daily.PrecipitationProbability, i),
                (int)At(daily.Code, i))).ToList();
            var forecast = new WeatherForecast(place, current.Temperature ?? 0, (int)(current.Code ?? 0), current.Wind ?? 0, hours, days, clock.UtcNow);
            lock (_lock)
            {
                _cache[key] = forecast;
            }

            return Result<WeatherForecast>.Success(forecast);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
        {
            return Result<WeatherForecast>.Failure(new Error("weather.unavailable", "Wetter gerade nicht erreichbar."));
        }
    }

    public async Task<Result<IReadOnlyList<WeatherPlace>>> SearchAsync(string name, CancellationToken cancellationToken = default)
    {
        var query = (name ?? string.Empty).Trim();
        if (query.Length is < 2 or > 80)
        {
            return Result<IReadOnlyList<WeatherPlace>>.Failure(new Error("weather.search", "Bitte einen Ortsnamen mit 2 bis 80 Zeichen eingeben."));
        }

        try
        {
            var response = await http.GetFromJsonAsync<GeocodingResponse>(
                $"{GeocodingBase}?name={Uri.EscapeDataString(query)}&count=6&language=de&format=json", cancellationToken).ConfigureAwait(false);
            IReadOnlyList<WeatherPlace> places = [.. (response?.Results ?? [])
                .Where(r => !string.IsNullOrWhiteSpace(r.Name))
                .Select(r => new WeatherPlace(r.Name!, r.Latitude, r.Longitude, Region(r)))];
            return Result<IReadOnlyList<WeatherPlace>>.Success(places);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
        {
            return Result<IReadOnlyList<WeatherPlace>>.Failure(new Error("weather.unavailable", "Ortssuche gerade nicht erreichbar."));
        }
    }

    private static string? Region(GeocodingResult r)
    {
        var parts = new[] { r.Admin1, r.Country }.Where(p => !string.IsNullOrWhiteSpace(p) && p != r.Name).Distinct().ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static double At(IReadOnlyList<double?>? values, int index)
        => values is not null && index < values.Count && values[index] is { } v ? v : 0;

    private sealed record ForecastResponse(
        [property: JsonPropertyName("utc_offset_seconds")] int UtcOffsetSeconds,
        [property: JsonPropertyName("current")] CurrentBlock? Current,
        [property: JsonPropertyName("hourly")] HourlyBlock? Hourly,
        [property: JsonPropertyName("daily")] DailyBlock? Daily);

    private sealed record CurrentBlock(
        [property: JsonPropertyName("temperature_2m")] double? Temperature,
        [property: JsonPropertyName("weather_code")] double? Code,
        [property: JsonPropertyName("wind_speed_10m")] double? Wind);

    private sealed record HourlyBlock(
        [property: JsonPropertyName("time")] IReadOnlyList<long> Time,
        [property: JsonPropertyName("temperature_2m")] IReadOnlyList<double?>? Temperature,
        [property: JsonPropertyName("precipitation_probability")] IReadOnlyList<double?>? PrecipitationProbability,
        [property: JsonPropertyName("precipitation")] IReadOnlyList<double?>? Precipitation,
        [property: JsonPropertyName("weather_code")] IReadOnlyList<double?>? Code);

    private sealed record DailyBlock(
        [property: JsonPropertyName("time")] IReadOnlyList<long> Time,
        [property: JsonPropertyName("temperature_2m_min")] IReadOnlyList<double?>? Min,
        [property: JsonPropertyName("temperature_2m_max")] IReadOnlyList<double?>? Max,
        [property: JsonPropertyName("precipitation_probability_max")] IReadOnlyList<double?>? PrecipitationProbability,
        [property: JsonPropertyName("weather_code")] IReadOnlyList<double?>? Code);

    private sealed record GeocodingResponse([property: JsonPropertyName("results")] IReadOnlyList<GeocodingResult>? Results);

    private sealed record GeocodingResult(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("latitude")] double Latitude,
        [property: JsonPropertyName("longitude")] double Longitude,
        [property: JsonPropertyName("country")] string? Country,
        [property: JsonPropertyName("admin1")] string? Admin1);
}

/// <summary>Demo-Wetter (ohne Netzwerk): bewölkt, ab 15 Uhr Regen, Orte Wien/Graz/Linz/Salzburg.</summary>
public sealed class DemoWeatherProvider(IClock clock) : IWeatherProvider
{
    private static readonly WeatherPlace[] Places =
    [
        new("Wien", 48.21, 16.37, "Wien, Österreich"),
        new("Graz", 47.07, 15.44, "Steiermark, Österreich"),
        new("Linz", 48.31, 14.29, "Oberösterreich, Österreich"),
        new("Salzburg", 47.80, 13.04, "Salzburg, Österreich"),
    ];

    public string Name => "Demo";

    public Task<Result<WeatherForecast>> GetForecastAsync(WeatherPlace place, CancellationToken cancellationToken = default)
    {
        var zone = clock.LocalTimeZone;
        var localToday = TimeZoneInfo.ConvertTime(clock.UtcNow, zone).Date;
        var hours = new List<HourlyWeather>();
        for (var h = 0; h < 48; h++)
        {
            var local = localToday.AddHours(h);
            var utc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
            var wet = local.Hour is >= 15 and <= 20;
            hours.Add(new HourlyWeather(utc, 2 + (4 * Math.Sin((local.Hour - 8) / 24d * Math.PI * 2)), wet ? 70 : 10, wet ? 1.2 : 0, wet ? 61 : 3));
        }

        var days = Enumerable.Range(0, 3).Select(d => new DailyWeather(DateOnly.FromDateTime(localToday.AddDays(d)), -1 + d, 6 + d, d == 0 ? 70 : 20, d == 0 ? 61 : 2)).ToList();
        return Task.FromResult(Result<WeatherForecast>.Success(new WeatherForecast(place, 4, 3, 12, hours, days, clock.UtcNow)));
    }

    public Task<Result<IReadOnlyList<WeatherPlace>>> SearchAsync(string name, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WeatherPlace> hits = [.. Places.Where(p => p.Name.StartsWith((name ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))];
        return Task.FromResult(Result<IReadOnlyList<WeatherPlace>>.Success(hits));
    }
}

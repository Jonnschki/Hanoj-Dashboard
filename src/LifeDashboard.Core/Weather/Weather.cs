using System.Globalization;
using System.Text.RegularExpressions;
using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Weather;

/// <summary>Ein Ort für die Wettervorhersage (aus der Ortssuche).</summary>
public sealed record WeatherPlace(string Name, double Latitude, double Longitude, string? Region = null)
{
    /// <summary>"Wien, Österreich" bzw. nur der Name.</summary>
    public string Label => string.IsNullOrWhiteSpace(Region) ? Name : $"{Name}, {Region}";
}

/// <summary>Vorhersage für eine Stunde.</summary>
public sealed record HourlyWeather(DateTimeOffset StartUtc, double TemperatureC, int PrecipitationProbability, double PrecipitationMm, int Code);

/// <summary>Vorhersage für einen lokalen Tag.</summary>
public sealed record DailyWeather(DateOnly Date, double MinC, double MaxC, int PrecipitationProbability, int Code);

/// <summary>Aktuelles Wetter plus Stunden (heute, morgen) und Tage.</summary>
public sealed record WeatherForecast(
    WeatherPlace Place,
    double TemperatureC,
    int Code,
    double WindKmh,
    IReadOnlyList<HourlyWeather> Hours,
    IReadOnlyList<DailyWeather> Days,
    DateTimeOffset FetchedUtc);

/// <summary>Wetterdienst (Open-Meteo bzw. Demo).</summary>
public interface IWeatherProvider
{
    string Name { get; }

    Task<Result<WeatherForecast>> GetForecastAsync(WeatherPlace place, CancellationToken cancellationToken = default);

    /// <summary>Ortssuche nach Namen (höchstens einige Treffer).</summary>
    Task<Result<IReadOnlyList<WeatherPlace>>> SearchAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>WMO-Wettercodes (wie Open-Meteo sie liefert) als deutscher Text und Symbol.</summary>
public static class WeatherCodes
{
    public static (string Text, string Symbol) Describe(int code) => code switch
    {
        0 => ("Klar", "☀️"),
        1 => ("Überwiegend klar", "🌤️"),
        2 => ("Teils bewölkt", "⛅"),
        3 => ("Bewölkt", "☁️"),
        45 or 48 => ("Nebel", "🌫️"),
        51 or 53 or 55 => ("Nieselregen", "🌦️"),
        56 or 57 => ("Gefrierender Niesel", "🌧️"),
        61 or 63 => ("Regen", "🌧️"),
        65 => ("Starker Regen", "🌧️"),
        66 or 67 => ("Gefrierender Regen", "🌧️"),
        71 or 73 or 75 or 77 => ("Schnee", "🌨️"),
        80 or 81 or 82 => ("Regenschauer", "🌦️"),
        85 or 86 => ("Schneeschauer", "🌨️"),
        95 => ("Gewitter", "⛈️"),
        96 or 99 => ("Gewitter mit Hagel", "⛈️"),
        _ => ("Unbekannt", "🌡️"),
    };

    public static bool IsSnow(int code) => code is 71 or 73 or 75 or 77 or 85 or 86;
}

/// <summary>Kurze Hinweise aus der Vorhersage: Regen heute, Wetter zu Terminen im Freien.</summary>
public static partial class WeatherAdvice
{
    /// <summary>Ab dieser Wahrscheinlichkeit (%) gilt eine Stunde als nass.</summary>
    public const int WetProbability = 50;

    // Termine, bei denen das Wetter zählt (Wortanfang, damit "Ablauf" nicht als "Lauf" gilt).
    [GeneratedRegex(@"(?<!\p{L})(lauf|jogg|running|run(?!\p{L})|rad(?!\p{L})|radfahr|radtour|rennrad|bike|mtb|wander|hike|fußball|fussball|tennis|golf|padel|ski|langlauf|spazier|grill|picknick|outdoor|biergarten|garten|segeln|klettern|kletter|beachvolley)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutdoorPattern();

    public static bool IsOutdoor(string? title) => !string.IsNullOrWhiteSpace(title) && OutdoorPattern().IsMatch(title);

    private static bool IsWet(HourlyWeather h) => h.PrecipitationProbability >= WetProbability || h.PrecipitationMm >= 0.5;

    /// <summary>"Regen ab 15 Uhr" / "Regen jetzt" / "Schnee ab 9 Uhr" für den Rest des lokalen Tages, sonst null.</summary>
    public static string? RainHint(WeatherForecast forecast, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(forecast);
        var today = LocalDate(nowUtc, zone);
        var first = forecast.Hours
            .Where(h => h.StartUtc + TimeSpan.FromHours(1) > nowUtc && LocalDate(h.StartUtc, zone) == today)
            .OrderBy(h => h.StartUtc)
            .FirstOrDefault(IsWet);
        if (first is null)
        {
            return null;
        }

        var what = WeatherCodes.IsSnow(first.Code) ? "Schnee" : first.Code >= 95 ? "Gewitter" : "Regen";
        return first.StartUtc <= nowUtc
            ? $"{what} jetzt"
            : $"{what} ab {TimeZoneInfo.ConvertTime(first.StartUtc, zone).Hour} Uhr";
    }

    /// <summary>Hinweise zu Terminen im Freien in den nächsten 36 Stunden: "Laufen um 18 Uhr – Regen wahrscheinlich (70 %)".</summary>
    public static IReadOnlyList<string> EventHints(WeatherForecast forecast, IEnumerable<(string Title, DateTimeOffset StartUtc)> events, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(forecast);
        ArgumentNullException.ThrowIfNull(events);
        var hints = new List<string>();
        foreach (var (title, start) in events.Where(e => e.StartUtc >= nowUtc && e.StartUtc < nowUtc.AddHours(36) && IsOutdoor(e.Title)).OrderBy(e => e.StartUtc))
        {
            var hour = forecast.Hours.FirstOrDefault(h => h.StartUtc <= start && start < h.StartUtc.AddHours(1));
            if (hour is null)
            {
                continue;
            }

            var local = TimeZoneInfo.ConvertTime(start, zone);
            var day = LocalDate(start, zone) == LocalDate(nowUtc, zone) ? string.Empty : "morgen ";
            var when = $"{Short(title)} {day}um {local.ToString(local.Minute == 0 ? "%H" : "H:mm", CultureInfo.InvariantCulture)} Uhr";
            if (IsWet(hour))
            {
                var what = WeatherCodes.IsSnow(hour.Code) ? "Schnee" : hour.Code >= 95 ? "Gewitter" : "Regen";
                hints.Add($"{when} – {what} wahrscheinlich ({hour.PrecipitationProbability} %)");
            }
            else if (hour.TemperatureC <= 0)
            {
                hints.Add($"{when} – Frost ({Degrees(hour.TemperatureC)})");
            }
            else if (hour.TemperatureC >= 30)
            {
                hints.Add($"{when} – Hitze ({Degrees(hour.TemperatureC)})");
            }
        }

        return hints;
    }

    /// <summary>"Wien: ☁️ 4° · 2°/6° · Regen ab 15 Uhr" für Digest und Push.</summary>
    public static string DigestLine(WeatherForecast forecast, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(forecast);
        var (_, symbol) = WeatherCodes.Describe(forecast.Code);
        var line = $"Wetter {forecast.Place.Name}: {symbol} {Degrees(forecast.TemperatureC)}";
        if (forecast.Days.FirstOrDefault(d => d.Date == LocalDate(nowUtc, zone)) is { } today)
        {
            line += $" · {Degrees(today.MinC)}/{Degrees(today.MaxC)}";
        }

        return RainHint(forecast, nowUtc, zone) is { } rain ? $"{line} · {rain}" : line;
    }

    public static string Degrees(double celsius)
        => (Math.Round(celsius, MidpointRounding.AwayFromZero) + 0.0) // + 0.0: aus −0 wird 0
            .ToString("0", CultureInfo.InvariantCulture).Replace("-", "−", StringComparison.Ordinal) + "°";

    private static DateOnly LocalDate(DateTimeOffset utc, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);

    private static string Short(string title) => title.Length > 30 ? title[..29].TrimEnd() + "…" : title;
}

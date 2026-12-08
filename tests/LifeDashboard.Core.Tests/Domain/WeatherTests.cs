using LifeDashboard.Core.Weather;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class WeatherTests
{
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    // 8. Dezember 2026, 09:00 Wien = 08:00 UTC
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    private static WeatherForecast Forecast(Func<int, (int Probability, double Temp, int Code)> hour)
    {
        var start = new DateTimeOffset(2026, 12, 7, 23, 0, 0, TimeSpan.Zero); // 00:00 Wien
        var hours = Enumerable.Range(0, 48).Select(h =>
        {
            var (p, t, c) = hour(h % 24);
            return new HourlyWeather(start.AddHours(h), t, p, 0, c);
        }).ToList();
        return new WeatherForecast(new WeatherPlace("Wien", 48.2, 16.4), 3.6, 3, 10, hours, [new DailyWeather(new DateOnly(2026, 12, 8), -0.4, 6.5, 70, 61)], Now);
    }

    [Fact]
    public void Rain_hint_names_the_first_wet_hour_of_the_rest_of_today()
    {
        var rainAt15 = Forecast(h => h >= 15 ? (70, 5, 61) : (10, 5, 3));
        WeatherAdvice.RainHint(rainAt15, Now, Vienna).Should().Be("Regen ab 15 Uhr");
        WeatherAdvice.RainHint(rainAt15, Now.AddHours(8), Vienna).Should().Be("Regen jetzt");

        var earlyRainOnly = Forecast(h => h < 8 ? (90, 5, 61) : (10, 5, 3));
        WeatherAdvice.RainHint(earlyRainOnly, Now, Vienna).Should().BeNull("Regen am Morgen ist vorbei, morgen zählt nicht");

        WeatherAdvice.RainHint(Forecast(h => h == 11 ? (80, -2, 73) : (0, -2, 3)), Now, Vienna).Should().Be("Schnee ab 11 Uhr");
    }

    [Fact]
    public void Digest_line_shows_symbol_temperature_range_and_rain()
    {
        var line = WeatherAdvice.DigestLine(Forecast(h => h >= 15 ? (70, 5, 61) : (10, 5, 3)), Now, Vienna);

        line.Should().Be("Wetter Wien: ☁️ 4° · 0°/7° · Regen ab 15 Uhr", "−0,4 wird 0, nicht −0");
        WeatherAdvice.Degrees(-3.4).Should().Be("−3°");
    }

    [Fact]
    public void Outdoor_appointments_get_a_hint_when_wet_freezing_or_hot()
    {
        var forecast = Forecast(h => h switch
        {
            18 => (80, 6, 61),
            7 => (0, -3, 0),
            _ => (0, 8, 1),
        });
        var at = (int hourVienna, int day) => new DateTimeOffset(2026, 12, 8 + day, hourVienna - 1, 0, 0, TimeSpan.Zero);

        var hints = WeatherAdvice.EventHints(forecast,
        [
            ("Laufen mit Anna", at(18, 0)),
            ("Ablaufbesprechung", at(18, 0)),
            ("Radtour", at(7, 1)),
            ("Tennis", at(12, 0)),
            ("Laufen", at(6, 0)),
        ], Now, Vienna);

        hints.Should().Equal("Laufen mit Anna um 18 Uhr – Regen wahrscheinlich (80 %)", "Radtour morgen um 7 Uhr – Frost (−3°)");
        WeatherAdvice.IsOutdoor("Fußball-Training").Should().BeTrue();
        WeatherAdvice.IsOutdoor("Verlauf prüfen").Should().BeFalse();
    }
}

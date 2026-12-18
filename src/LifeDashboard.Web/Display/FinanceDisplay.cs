using System.Globalization;

namespace LifeDashboard.Web.Display;

/// <summary>Formatierung für die Finanzen-Seiten (Beträge, Prozente, Farbklasse). Reine Anzeige, keine Logik.</summary>
public static class FinanceDisplay
{
    public static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    public static string MonthName(int year, int month) => new DateTime(year, month, 1).ToString("MMMM yyyy", De);

    public static string Number(decimal value) => value.ToString("#,0.####", De);

    public static string Money(decimal value, string currency = "EUR")
        => value.ToString("#,0.00", De) + " " + (currency is "EUR" or "" ? "€" : currency);

    public static string Signed(decimal value) => (value > 0 ? "+" : value < 0 ? "−" : string.Empty) + Math.Abs(value).ToString("#,0.00", De);

    public static string Signed(decimal? value) => value is { } v ? Signed(v) : "–";

    public static string Percent(decimal? value) => value is { } v ? (v > 0 ? "+" : v < 0 ? "−" : string.Empty) + Math.Abs(v).ToString("0.0", De) + " %" : "–";

    /// <summary>CSS-Klasse für positive/negative Werte (Farbe kommt aus app.css).</summary>
    public static string Css(decimal value) => value > 0 ? "up" : value < 0 ? "down" : string.Empty;

    public static string Css(decimal? value) => value is { } v ? Css(v) : string.Empty;
}

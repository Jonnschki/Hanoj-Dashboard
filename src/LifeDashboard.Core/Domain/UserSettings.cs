using LifeDashboard.Core.Common;
using LifeDashboard.Core.Sync;

namespace LifeDashboard.Core.Domain;

/// <summary>
/// Vom Nutzer in der App geänderte Einstellungen (persistiert über <see cref="Abstractions.IUserSettingsStore"/>).
/// Technische Einstellungen (Client-IDs, Sync-Fenster, Konfliktstrategie) bleiben in appsettings.json.
/// Neue Eigenschaften brauchen immer einen sinnvollen Default, damit ältere gespeicherte Stände weiter ladbar sind.
/// </summary>
public sealed record UserSettings
{
    /// <summary>
    /// True, sobald der Nutzer die Kalenderauswahl einmal gespeichert hat.
    /// Vorher gelten alle eigenen Kalender als ausgewählt.
    /// </summary>
    public bool HasCalendarSelection { get; init; }

    /// <summary>IDs der eigenen Kalender, die untereinander gespiegelt werden.</summary>
    public IReadOnlyList<string> SelectedCalendarIds { get; init; } = [];

    /// <summary>Zielkalender für Sportaktivitäten (null = automatisch: erster eigener Kalender mit "Sport" im Namen).</summary>
    public string? ActivityTargetCalendarId { get; init; }

    /// <summary>Zuletzt beim Anlegen eines Termins gewählter Kalender (null = noch nie, dann erster eigener Kalender).</summary>
    public string? LastEventCalendarId { get; init; }

    /// <summary>Detailstufe für privat ↔ Arbeit. Default: nur "Beschäftigt".</summary>
    public MirrorDetailLevel PrivateWorkDetailLevel { get; init; } = MirrorDetailLevel.BusyOnly;

    /// <summary>Uhrzeit des Daily Digests (lokal).</summary>
    public TimeOnly DigestTime { get; init; } = new(6, 30);

    /// <summary>
    /// Weitere Digest-Zeitpunkte über den Tag (Web: je ein Push). Leer = nur <see cref="DigestTime"/>.
    /// Siehe <see cref="EffectiveDigestTimes"/>.
    /// </summary>
    public IReadOnlyList<TimeOnly> DigestTimes { get; init; } = [];

    /// <summary>Digest als Push an die angemeldeten Geräte schicken (Web).</summary>
    public bool DigestPushEnabled { get; init; } = true;

    /// <summary>Digest zusätzlich per E-Mail schicken (Web, E-Mail-Bot; nur an eine bestätigte Adresse).</summary>
    public bool DigestMailEnabled { get; init; }

    /// <summary>Quellen (z. B. "Bloomberg") für die Schlagzeilen im Digest. Leer = alle Quellen.</summary>
    public IReadOnlyList<string> DigestSources { get; init; } = [];

    /// <summary>Themen für die Schlagzeilen im Digest. Leer = alle Themen.</summary>
    public IReadOnlyList<NewsCategory> DigestCategories { get; init; } = [];

    /// <summary>Wochenrückblick per Mail (und kurz per Push) verschicken.</summary>
    public bool WeeklyReviewEnabled { get; init; }

    /// <summary>Tag des Wochenrückblicks (lokal). Default Sonntag.</summary>
    public DayOfWeek WeeklyReviewDay { get; init; } = DayOfWeek.Sunday;

    /// <summary>Uhrzeit des Wochenrückblicks (lokal). Default 18:00.</summary>
    public TimeOnly WeeklyReviewTime { get; init; } = new(18, 0);

    /// <summary>Kein automatischer Digest (keine Uhrzeit gewählt). Die Digest-Seite und „Jetzt schicken“ gehen weiterhin.</summary>
    public bool DigestOff { get; init; }

    /// <summary>Anzahl Schlagzeilen im Digest (1–10).</summary>
    public int DigestHeadlineCount { get; init; } = 5;

    /// <summary>Maximal so viele Digest-Zeitpunkte pro Tag.</summary>
    public const int MaxDigestTimes = 8;

    /// <summary>Alle Digest-Zeitpunkte, sortiert und eindeutig.</summary>
    public IReadOnlyList<TimeOnly> EffectiveDigestTimes => DigestTimes.Count > 0
        ? DigestTimes.Distinct().Order().ToList()
        : [DigestTime];

    /// <summary>Gehört die Meldung laut Auswahl in den Digest?</summary>
    public bool IncludesInDigest(NewsItem item)
        => (DigestSources.Count == 0 || DigestSources.Contains(item.Source, StringComparer.Ordinal))
        && (DigestCategories.Count == 0 || DigestCategories.Contains(item.Category));

    /// <summary>
    /// Zerlegt "06:30, 12:00 18:00" in Uhrzeiten (sortiert, eindeutig, höchstens <see cref="MaxDigestTimes"/>).
    /// Ungültige Einträge werden gemeldet, nichts wird stillschweigend verworfen.
    /// </summary>
    public static Result<IReadOnlyList<TimeOnly>> ParseDigestTimes(string? input)
    {
        var times = new List<TimeOnly>();
        foreach (var part in (input ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var text = part.Replace('.', ':');
            if (!text.Contains(':', StringComparison.Ordinal) && int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var hour))
            {
                text = $"{hour}:00";
            }

            if (!TimeOnly.TryParseExact(text, ["H:mm", "HH:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time))
            {
                return Result<IReadOnlyList<TimeOnly>>.Failure(new Error("digest.time", $"„{part}“ ist keine Uhrzeit (Beispiel: 06:30, 12:00, 18:00)."));
            }

            times.Add(time);
        }

        var distinct = times.Distinct().Order().ToList();
        if (distinct.Count == 0)
        {
            return Result<IReadOnlyList<TimeOnly>>.Failure(new Error("digest.time", "Mindestens eine Uhrzeit angeben (Beispiel: 06:30)."));
        }

        return distinct.Count > MaxDigestTimes
            ? Result<IReadOnlyList<TimeOnly>>.Failure(new Error("digest.time", $"Höchstens {MaxDigestTimes} Uhrzeiten pro Tag."))
            : Result<IReadOnlyList<TimeOnly>>.Success(distinct);
    }

    /// <summary>Wochenziel: so viele Sporteinheiten pro Woche (1–14). Grundlage für die Serie.</summary>
    public int SportWeeklyGoal { get; init; } = 3;

    /// <summary>Optionales Wochenziel in Kilometern (alle Ausdauer-Einheiten). 0 = aus.</summary>
    public int SportWeeklyKmGoal { get; init; }

    /// <summary>Optionales Wochenziel in Minuten Bewegungszeit (alle Einheiten). 0 = aus.</summary>
    public int SportWeeklyMinutesGoal { get; init; }

    /// <summary>Eigene Watchlist. Leer = Watchlist aus appsettings.json verwenden.</summary>
    public IReadOnlyList<string> Watchlist { get; init; } = [];

    /// <summary>Eigene Kategorie-Regeln fürs Budget (gehen den eingebauten Stichwörtern vor).</summary>
    public IReadOnlyList<Finance.CategoryRule> BudgetRules { get; init; } = [];

    /// <summary>Monatsbudget je Kategorie.</summary>
    public IReadOnlyList<Finance.BudgetLimit> BudgetLimits { get; init; } = [];

    /// <summary>Zuletzt verwendete Spaltenzuordnung für den CSV-Import der Bank (null = jedes Mal raten).</summary>
    public Finance.CsvMapping? BankCsvMapping { get; init; }

    /// <summary>Gewählter Ort für das Wetter (Dashboard, Digest). Null = Standard (<see cref="DefaultWeatherPlace"/>).</summary>
    public Weather.WeatherPlace? WeatherPlace { get; init; }

    /// <summary>Wetter ausblenden (Dashboard, Digest, Rückblick).</summary>
    public bool WeatherHidden { get; init; }

    /// <summary>Ohne eigene Wahl gilt Wien, damit das Wetter sofort funktioniert.</summary>
    public static readonly Weather.WeatherPlace DefaultWeatherPlace = new("Wien", 48.21, 16.37, "Österreich");

    /// <summary>Ort, für den das Wetter angezeigt wird; null nur, wenn das Wetter ausgeblendet ist.</summary>
    public Weather.WeatherPlace? EffectiveWeatherPlace => WeatherHidden ? null : WeatherPlace ?? DefaultWeatherPlace;

    /// <summary>
    /// Abonnierte ICS-Kalender fremder Personen/Firmen (immer read-only).
    /// Die URL selbst ist geheim und liegt NICHT hier, sondern im <see cref="Abstractions.ISecureTokenStore"/>
    /// unter <see cref="IcsSubscription.SecretKey"/>.
    /// </summary>
    public IReadOnlyList<IcsSubscription> IcsSubscriptions { get; init; } = [];

    /// <summary>Spiegelungsregeln aus den Einstellungen. Gleiche Kategorie spiegelt immer voll.</summary>
    public SyncRules ToRules() => new()
    {
        Rules =
        [
            new(CalendarCategory.Private, CalendarCategory.Private, MirrorDetailLevel.Full),
            new(CalendarCategory.Work, CalendarCategory.Work, MirrorDetailLevel.Full),
            new(CalendarCategory.Private, CalendarCategory.Work, PrivateWorkDetailLevel),
            new(CalendarCategory.Work, CalendarCategory.Private, PrivateWorkDetailLevel),
        ],
    };

    /// <summary>Eigene Watchlist oder, falls leer, die übergebene Standardliste.</summary>
    public IReadOnlyList<string> EffectiveWatchlist(IReadOnlyList<string> fallback) => Watchlist.Count > 0 ? Watchlist : fallback;

    /// <summary>Zerlegt eine kommagetrennte Eingabe in bereinigte, eindeutige Symbole (Großbuchstaben).</summary>
    public static IReadOnlyList<string> ParseWatchlist(string? input) => (input ?? string.Empty)
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(s => s.ToUpperInvariant())
        .Distinct(StringComparer.Ordinal)
        .ToList();
}

using System.Text;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Sport;
using Microsoft.Extensions.Logging;

namespace LifeDashboard.Web.Services;

/// <summary>Inhalt des Daily Digest inkl. Schlagzeilen.</summary>
public sealed record DigestContent(
    DailyDigest Digest,
    IReadOnlyList<(CalendarInfo Calendar, CalendarEvent Event)> Events,
    IReadOnlyList<NewsStory> Headlines,
    string MarketSource)
{
    /// <summary>Wetterzeile ("Wetter Wien: ☁️ 4° · 2°/6° · Regen ab 15 Uhr"), null ohne Ort.</summary>
    public string? WeatherLine { get; init; }

    /// <summary>Wetterhinweise zu Terminen im Freien.</summary>
    public IReadOnlyList<string> WeatherHints { get; init; } = [];

    /// <summary>Heute oder früher fällige, offene Aufgaben.</summary>
    public IReadOnlyList<LifeDashboard.Core.Todos.TodoItem> Todos { get; init; } = [];

    /// <summary>Kurzzeile zu den fälligen Aufgaben, null ohne.</summary>
    public string? TodoLine { get; init; }

    /// <summary>Heute noch offene Gewohnheiten.</summary>
    public IReadOnlyList<LifeDashboard.Core.Habits.HabitStatus> OpenHabits { get; init; } = [];

    /// <summary>Kurzzeile zu den heute noch offenen Gewohnheiten, null ohne.</summary>
    public string? HabitLine { get; init; }

    /// <summary>Sportzeile (Wochenziel, Serie, letzte Einheit), null ohne Aktivitäten.</summary>
    public string? SportLine { get; init; }

    /// <summary>Text für die Benachrichtigung.</summary>
    public string NotificationText => Digest.ToNotificationText() + (Headlines.Count > 0 ? $" · Top: {Headlines[0].Headline.Title}" : string.Empty);

    /// <summary>Text für den Push über den Tag: Schlagzeilen zuerst (je Zeile mit Quelle), dann Termine und Kurse.</summary>
    public string PushText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var story in Headlines)
            {
                var title = story.Headline.Title.Length > 140 ? story.Headline.Title[..139] + "…" : story.Headline.Title;
                sb.Append("• ").Append(title).Append(" (").Append(story.Headline.Source).Append(")\n");
            }

            if (Headlines.Count == 0)
            {
                sb.Append("Keine neuen Schlagzeilen aus deiner Auswahl.\n");
            }

            sb.Append(Digest.ToNotificationText());
            if (WeatherLine is not null)
            {
                sb.Append('\n').Append(WeatherLine);
            }

            foreach (var hint in WeatherHints)
            {
                sb.Append("\n☂ ").Append(hint);
            }

            if (TodoLine is not null)
            {
                sb.Append('\n').Append(TodoLine);
            }

            if (HabitLine is not null)
            {
                sb.Append('\n').Append(HabitLine);
            }

            if (SportLine is not null)
            {
                sb.Append('\n').Append(SportLine);
            }

            return sb.ToString();
        }
    }
}

/// <summary>Stellt den Digest zusammen (für Digest-Seite und Zeitplaner). Netzwerkfehler führen zu einem Digest ohne den jeweiligen Teil.</summary>
public sealed class DigestService(SyncCoordinator sync, DailyDigestBuilder builder, IMarketDataProvider markets, NewsCoordinator news, IActivityProvider activities, LifeDashboard.Infrastructure.Persistence.SqliteTodoStore todos, LifeDashboard.Infrastructure.Persistence.SqliteHabitStore habits, LifeDashboard.Core.Weather.IWeatherProvider weather, IClock clock, ILogger<DigestService> logger)
{
    public Task<DigestContent> BuildAsync(CancellationToken ct = default) => BuildAsync([], ct);

    /// <summary>
    /// Schlagzeilen nach der Auswahl in den Einstellungen (Quellen, Themen, Anzahl).
    /// Geschichten mit einem Link aus <paramref name="alreadySent"/> fallen weg (schon in einem früheren Digest des Tages).
    /// </summary>
    public async Task<DigestContent> BuildAsync(IReadOnlyCollection<string> alreadySent, CancellationToken ct = default)
    {
        var settings = await sync.GetUserSettingsAsync(ct);
        var events = await sync.GetEventsAsync(builder.TodayRange(), ct);
        var quotes = await markets.GetQuotesAsync(await sync.GetWatchlistAsync(ct), ct);

        IReadOnlyList<NewsStory> headlines = [];
        try
        {
            var sent = alreadySent.ToHashSet(StringComparer.Ordinal);
            headlines = (await news.GetStoriesAsync(settings.IncludesInDigest, ct))
                .Where(s => !s.Coverage.Any(c => sent.Contains(c.Link.AbsoluteUri)))
                .Take(Math.Clamp(settings.DigestHeadlineCount, 1, 10))
                .ToList();
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation("Digest ohne Schlagzeilen: {Error}", ex.HttpRequestError);
        }

        var digest = builder.Build(events.Select(e => e.Event), quotes.IsSuccess ? quotes.Value : [], markets.Name);
        var todays = events.Where(e => digest.TodaysEvents.Contains(e.Event)).ToList();
        string? sportLine = null;
        try
        {
            var sport = await activities.GetActivitiesAsync(clock.UtcNow.AddDays(-365), ct);
            sportLine = sport.IsSuccess ? SportAnalysis.DigestLine(sport.Value, clock.UtcNow, clock.LocalTimeZone, settings.SportWeeklyGoal, settings.SportWeeklyKmGoal, settings.SportWeeklyMinutesGoal) : null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation("Digest ohne Sport: {Error}", ex.HttpRequestError);
        }

        string? weatherLine = null;
        IReadOnlyList<string> weatherHints = [];
        if (settings.EffectiveWeatherPlace is { } place && (await weather.GetForecastAsync(place, ct)) is { IsSuccess: true } forecast)
        {
            weatherLine = LifeDashboard.Core.Weather.WeatherAdvice.DigestLine(forecast.Value, clock.UtcNow, clock.LocalTimeZone);
            var upcoming = await sync.GetEventsAsync(new DateRange(clock.UtcNow, clock.UtcNow.AddHours(36)), ct);
            weatherHints = LifeDashboard.Core.Weather.WeatherAdvice.EventHints(
                forecast.Value,
                upcoming.Where(e => e.Event.Schedule is TimedSchedule).Select(e => (e.Event.Title, ((TimedSchedule)e.Event.Schedule).StartUtc)),
                clock.UtcNow,
                clock.LocalTimeZone);
        }

        var agenda = LifeDashboard.Core.Todos.TodoAgenda.From(await todos.GetAllAsync(), digest.Date, clock.UtcNow);
        var habitStatus = LifeDashboard.Core.Habits.HabitTracker.Evaluate(await habits.GetHabitsAsync(), await habits.GetChecksAsync(digest.Date.AddDays(-7)), digest.Date);
        return new DigestContent(digest, todays, headlines, quotes.IsSuccess ? markets.Name : "Kurse nicht verfügbar")
        {
            SportLine = sportLine,
            Todos = agenda.DueNow,
            TodoLine = agenda.DigestLine(),
            OpenHabits = [.. habitStatus.Where(h => h.IsOpenToday)],
            HabitLine = LifeDashboard.Core.Habits.HabitTracker.DigestLine(habitStatus),
            WeatherLine = weatherLine,
            WeatherHints = weatherHints,
        };
    }
}

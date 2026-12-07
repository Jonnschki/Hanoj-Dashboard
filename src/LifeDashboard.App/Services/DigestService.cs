using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Core.Domain;
using Microsoft.Extensions.Logging;

namespace LifeDashboard.App.Services;

/// <summary>Inhalt des Daily Digest inkl. Schlagzeilen.</summary>
public sealed record DigestContent(
    DailyDigest Digest,
    IReadOnlyList<(CalendarInfo Calendar, CalendarEvent Event)> Events,
    IReadOnlyList<NewsStory> Headlines,
    string MarketSource)
{
    /// <summary>Text für die Benachrichtigung.</summary>
    public string NotificationText => Digest.ToNotificationText() + (Headlines.Count > 0 ? $" · Top: {Headlines[0].Headline.Title}" : string.Empty);
}

/// <summary>Stellt den Digest zusammen (für Digest-Seite und Zeitplaner). Netzwerkfehler führen zu einem Digest ohne den jeweiligen Teil.</summary>
public sealed class DigestService(SyncCoordinator sync, DailyDigestBuilder builder, IMarketDataProvider markets, NewsCoordinator news, ILogger<DigestService> logger)
{
    public async Task<DigestContent> BuildAsync(CancellationToken ct = default)
    {
        var events = await sync.GetEventsAsync(builder.TodayRange(), ct);
        var quotes = await markets.GetQuotesAsync(await sync.GetWatchlistAsync(ct), ct);

        IReadOnlyList<NewsStory> headlines = [];
        try
        {
            headlines = (await news.GetStoriesAsync(ct: ct)).Take(5).ToList();
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation("Digest ohne Schlagzeilen: {Error}", ex.HttpRequestError);
        }

        var digest = builder.Build(events.Select(e => e.Event), quotes.IsSuccess ? quotes.Value : [], markets.Name);
        var todays = events.Where(e => digest.TodaysEvents.Contains(e.Event)).ToList();
        return new DigestContent(digest, todays, headlines, quotes.IsSuccess ? markets.Name : "Kurse nicht verfügbar");
    }
}

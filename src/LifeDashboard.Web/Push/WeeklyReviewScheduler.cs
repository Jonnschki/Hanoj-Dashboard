using System.Globalization;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Services;
using LifeDashboard.Web.Users;

namespace LifeDashboard.Web.Push;

/// <summary>
/// Verschickt den Wochenrückblick am eingestellten Tag zur eingestellten Uhrzeit (Mail und, falls Geräte angemeldet,
/// ein kurzer Push). Prüft jede Minute; nach einem Neustart wird bis zu 2 Stunden nachgeholt, je Woche nur einmal
/// (gemerkt in der secrets.dat des Kontos).
/// </summary>
public sealed class WeeklyReviewScheduler(UserDirectory users, IClock clock, ILogger<WeeklyReviewScheduler> logger) : BackgroundService
{
    internal const string StateKey = "web.weeklyreview.sent";
    internal static readonly TimeSpan CatchUp = TimeSpan.FromHours(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Wochenrückblick fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Prüft alle aktiven Konten. Liefert die Zahl der verschickten Rückblicke.</summary>
    internal async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var sent = 0;
        foreach (var (_, services) in users.Active())
        {
            try
            {
                sent += await RunForUserAsync(services, ct) ? 1 : 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or SQLite.SQLiteException)
            {
                logger.LogWarning("Wochenrückblick für ein Konto fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }

        return sent;
    }

    /// <summary>Ist der Zeitpunkt (Tag + Uhrzeit, lokal) gerade fällig?</summary>
    internal static bool IsDue(DateTimeOffset localNow, DayOfWeek day, TimeOnly time)
    {
        if (localNow.DayOfWeek != day)
        {
            return false;
        }

        var now = TimeOnly.FromDateTime(localNow.DateTime);
        return now >= time && now.ToTimeSpan() - time.ToTimeSpan() < CatchUp;
    }

    private async Task<bool> RunForUserAsync(IServiceProvider services, CancellationToken ct)
    {
        var settings = await services.GetRequiredService<SyncCoordinator>().GetUserSettingsAsync(ct);
        var local = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone);
        if (!settings.WeeklyReviewEnabled || !IsDue(local, settings.WeeklyReviewDay, settings.WeeklyReviewTime))
        {
            return false;
        }

        var week = WeeklyReviewService.ReviewWeek(clock.UtcNow, clock.LocalTimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var store = services.GetRequiredService<ISecureTokenStore>();
        if (await store.GetAsync(StateKey) == week)
        {
            return false;
        }

        var mail = services.GetRequiredService<MailService>();
        var viaMail = (await mail.GetStatusAsync()).IsReady;
        var viaPush = (await services.GetRequiredService<PushSubscriptionStore>().GetAllAsync()).Count > 0;
        if (!viaMail && !viaPush)
        {
            return false;
        }

        // Erst merken, dann senden: lieber einmal keiner als zwei.
        await store.SetAsync(StateKey, week);
        var review = await services.GetRequiredService<WeeklyReviewService>().BuildAsync(ct);
        if (viaMail)
        {
            var result = await mail.SendWeeklyReviewAsync(review, ct);
            logger.LogInformation("Wochenrückblick per Mail: {Result}", result.IsSuccess ? "verschickt" : "fehlgeschlagen");
        }

        if (viaPush)
        {
            await services.GetRequiredService<WebPushSender>().SendAsync(new PushMessage($"Wochenrückblick {review.Title}", review.PushText, "/rueckblick", "weekly-review"), ct);
        }

        return true;
    }
}

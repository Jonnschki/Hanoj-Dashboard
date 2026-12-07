using LifeDashboard.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace LifeDashboard.App.Services;

/// <summary>
/// Zeigt den Digest einmal täglich zur eingestellten Uhrzeit als Benachrichtigung – solange die App läuft.
/// Wird die App erst nach der Uhrzeit geöffnet, kommt der Digest beim Start (einmal pro Tag).
/// Bewusst kein Hintergrunddienst (Vorgabe: App arbeitet auf Knopfdruck).
/// </summary>
public sealed class DigestScheduler(DigestService digest, SyncCoordinator sync, INotificationService notifications, IClock clock, ILogger<DigestScheduler> logger)
{
    private const string LastShownKey = "digest.lastShownDate";
    private IDispatcherTimer? _timer;

    public void Start(IDispatcher dispatcher)
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(1);
        _timer.Tick += async (_, _) => await CheckAsync();
        _timer.Start();
        _ = CheckAsync();
    }

    private async Task CheckAsync()
    {
        try
        {
            var settings = await sync.GetUserSettingsAsync();
            var local = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone);
            var today = DateOnly.FromDateTime(local.DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (TimeOnly.FromDateTime(local.DateTime) < settings.DigestTime || Preferences.Default.Get(LastShownKey, string.Empty) == today)
            {
                return;
            }

            Preferences.Default.Set(LastShownKey, today);
            var content = await digest.BuildAsync();
            await notifications.ShowAsync("Dein Tag", content.NotificationText);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
        {
            logger.LogWarning("Digest-Benachrichtigung fehlgeschlagen: {Type}", ex.GetType().Name);
        }
    }
}

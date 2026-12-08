using System.Globalization;
using System.Text.Json;
using LifeDashboard.Web.Services;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Users;

namespace LifeDashboard.Web.Push;

/// <summary>
/// Schickt jedem aktiven Konto den Digest zu seinen Uhrzeiten als Push an seine Geräte und/oder per E-Mail-Bot an die Kontoadresse.
/// Prüft jede Minute; verpasste Zeitpunkte (Neustart) werden nur kurz nachgeholt, siehe <see cref="DigestSchedule.CatchUpWindow"/>.
/// Was heute schon verschickt wurde, liegt in der secrets.dat des Kontos (übersteht einen Neustart, keine Doppel-Pushes).
/// </summary>
public sealed class DigestPushService(UserDirectory users, IClock clock, ILogger<DigestPushService> logger) : BackgroundService
{
    internal const string StateKey = "web.digest.state";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or JsonException)
            {
                logger.LogWarning("Digest-Push fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Prüft alle aktiven Konten. Liefert den zuletzt verschickten Zeitpunkt oder null.</summary>
    internal async Task<TimeOnly?> RunOnceAsync(CancellationToken ct)
    {
        TimeOnly? sent = null;
        foreach (var (_, services) in users.Active())
        {
            try
            {
                sent = await RunForUserAsync(services, ct) ?? sent;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or JsonException)
            {
                logger.LogWarning("Digest-Push für ein Konto fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }

        return sent;
    }

    /// <summary>Schickt einem Konto den Digest, falls ein Zeitpunkt fällig ist. Liefert den verschickten Zeitpunkt oder null.</summary>
    internal async Task<TimeOnly?> RunForUserAsync(IServiceProvider services, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var settings = await services.GetRequiredService<SyncCoordinator>().GetUserSettingsAsync(ct);
            var mail = services.GetRequiredService<MailService>();
            var viaPush = settings.DigestPushEnabled && (await services.GetRequiredService<PushSubscriptionStore>().GetAllAsync()).Count > 0;
            var viaMail = settings.DigestMailEnabled && (await mail.GetStatusAsync()).IsReady;
            if (settings.DigestOff || (!viaPush && !viaMail))
            {
                return null;
            }

            var local = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone);
            var today = DateOnly.FromDateTime(local.DateTime);
            var now = TimeOnly.FromDateTime(local.DateTime);
            var store = services.GetRequiredService<ISecureTokenStore>();
            var state = (await LoadAsync(store)).For(today);
            var times = settings.EffectiveDigestTimes;
            if (DigestSchedule.DueSlot(times, now, state) is not { } slot)
            {
                return null;
            }

            // Erst merken, dann senden: Lieber einmal kein Push als denselben Digest mehrfach.
            await SaveAsync(store, state.MarkSent(times, now, []));
            var content = await services.GetRequiredService<DigestService>().BuildAsync(state.SentLinks, ct);
            var links = content.Headlines.SelectMany(s => s.Coverage).Select(c => c.Link.AbsoluteUri);
            await SaveAsync(store, state.MarkSent(times, now, links));

            var title = $"Digest · {slot.ToString("HH:mm", CultureInfo.InvariantCulture)}";
            if (viaPush)
            {
                var result = await services.GetRequiredService<WebPushSender>().SendAsync(new PushMessage(title, content.PushText, "/digest", "digest"), ct);
                logger.LogInformation("Digest {Slot} verschickt: {Sent} Geräte, {Failed} fehlgeschlagen", slot, result.Sent, result.Failed);
            }

            if (viaMail)
            {
                var sent = await mail.SendDigestAsync(content, title, ct);
                logger.LogInformation("Digest {Slot} per Mail: {Result}", slot, sent.IsSuccess ? "verschickt" : "fehlgeschlagen");
            }

            return slot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<DigestDayState> LoadAsync(ISecureTokenStore store)
    {
        var stored = await store.GetAsync(StateKey);
        try
        {
            return stored is null ? DigestDayState.Empty(DateOnly.MinValue) : JsonSerializer.Deserialize<DigestDayState>(stored, Json) ?? DigestDayState.Empty(DateOnly.MinValue);
        }
        catch (JsonException)
        {
            return DigestDayState.Empty(DateOnly.MinValue);
        }
    }

    private static Task SaveAsync(ISecureTokenStore store, DigestDayState state) => store.SetAsync(StateKey, JsonSerializer.Serialize(state, Json));
}

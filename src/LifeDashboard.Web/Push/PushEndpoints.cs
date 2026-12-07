using LifeDashboard.Core.Abstractions;

namespace LifeDashboard.Web.Push;

/// <summary>Anmeldung eines Geräts für Push (vom Browser, wwwroot/js/pwa.js). Alle Endpunkte verlangen Login.</summary>
public static class PushEndpoints
{
    /// <summary>JSON aus PushSubscription.toJSON().</summary>
    public sealed record SubscriptionRequest(string? Endpoint, SubscriptionKeys? Keys);

    public sealed record SubscriptionKeys(string? P256dh, string? Auth);

    public sealed record UnsubscribeRequest(string? Endpoint);

    public static IEndpointRouteBuilder MapPush(this IEndpointRouteBuilder app)
    {
        app.MapGet("/push/schluessel", async (PushSubscriptionStore store) => Results.Text((await store.GetVapidKeysAsync()).PublicKey));

        app.MapPost("/push/abo", async (SubscriptionRequest request, HttpContext context, PushSubscriptionStore store, IClock clock) =>
        {
            if (!WebPushSender.IsAllowedEndpoint(request.Endpoint) || !ValidKeys(request.Keys))
            {
                return Results.BadRequest("Ungültiges Push-Abo.");
            }

            await store.AddAsync(new PushSubscriptionInfo(
                request.Endpoint!,
                request.Keys!.P256dh!,
                request.Keys.Auth!,
                DeviceName(context.Request.Headers.UserAgent.ToString()),
                clock.UtcNow));
            return Results.NoContent();
        });

        app.MapPost("/push/abo/entfernen", async (UnsubscribeRequest request, PushSubscriptionStore store) =>
        {
            if (string.IsNullOrEmpty(request.Endpoint))
            {
                return Results.BadRequest();
            }

            await store.RemoveAsync(request.Endpoint);
            return Results.NoContent();
        });

        return app;
    }

    private static bool ValidKeys(SubscriptionKeys? keys)
    {
        try
        {
            return keys?.P256dh is { Length: < 200 } p && keys.Auth is { Length: < 100 } a
                && PushBase64.Decode(p) is { Length: 65 } point && point[0] == 0x04
                && PushBase64.Decode(a).Length == 16;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Grobe Gerätebezeichnung aus dem User-Agent, damit die Liste unter Einstellungen lesbar ist.</summary>
    internal static string DeviceName(string userAgent)
    {
        var device = userAgent switch
        {
            _ when userAgent.Contains("iPhone", StringComparison.Ordinal) => "iPhone",
            _ when userAgent.Contains("iPad", StringComparison.Ordinal) => "iPad",
            _ when userAgent.Contains("Android", StringComparison.Ordinal) => "Android",
            _ when userAgent.Contains("Windows", StringComparison.Ordinal) => "Windows",
            _ when userAgent.Contains("Mac OS X", StringComparison.Ordinal) => "Mac",
            _ when userAgent.Contains("Linux", StringComparison.Ordinal) => "Linux",
            _ => "Gerät",
        };
        var browser = userAgent switch
        {
            _ when userAgent.Contains("Edg/", StringComparison.Ordinal) => "Edge",
            _ when userAgent.Contains("Firefox/", StringComparison.Ordinal) => "Firefox",
            _ when userAgent.Contains("Chrome/", StringComparison.Ordinal) => "Chrome",
            _ when userAgent.Contains("Safari/", StringComparison.Ordinal) || device is "iPhone" or "iPad" => "Safari",
            _ => null,
        };
        return browser is null ? device : $"{device} · {browser}";
    }
}

/// <summary>Benachrichtigungen der Web-App: Push an alle angemeldeten Geräte.</summary>
public sealed class WebPushNotificationService(WebPushSender sender, PushSubscriptionStore store) : INotificationService
{
    /// <summary>Die Erlaubnis erteilt der Browser auf dem Gerät (Einstellungen → Benachrichtigungen); hier nur: gibt es ein Gerät?</summary>
    public async Task<bool> EnsurePermissionAsync(CancellationToken cancellationToken = default) => (await store.GetAllAsync()).Count > 0;

    public Task ShowAsync(string title, string body, CancellationToken cancellationToken = default)
        => sender.SendAsync(new PushMessage(title, body), cancellationToken);

    /// <summary>Tägliche Zeitpunkte plant der Server selbst (Digest-Zeiten unter Einstellungen), nicht das Gerät.</summary>
    public Task ScheduleDailyAsync(TimeOnly localTime, string title, string body, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task CancelDailyAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

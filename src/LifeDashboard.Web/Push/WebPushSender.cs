using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace LifeDashboard.Web.Push;

/// <summary>Inhalt einer Push-Nachricht; der Service Worker (wwwroot/sw.js) zeigt sie an.</summary>
public sealed record PushMessage(string Title, string Body, string Url = "/", string? Tag = null);

/// <summary>Ergebnis eines Versands an alle Geräte.</summary>
public sealed record PushResult(int Sent, int Failed, int Removed);

/// <summary>
/// Sendet Push-Nachrichten an alle registrierten Geräte. Abgelaufene Abos (HTTP 404/410) werden entfernt.
/// </summary>
public sealed class WebPushSender(HttpClient http, PushSubscriptionStore store, IOptions<WebOptions> options, TimeProvider time, ILogger<WebPushSender> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Erlaubte Push-Dienste (Apple, Google, Mozilla, Microsoft). Andere Endpunkte werden nie angesprochen.</summary>
    private static readonly string[] AllowedHostSuffixes =
    [
        "push.apple.com",
        "fcm.googleapis.com",
        "push.services.mozilla.com",
        "notify.windows.com",
    ];

    /// <summary>Prüft, ob ein Endpunkt zu einem bekannten Push-Dienst gehört (HTTPS).</summary>
    public static bool IsAllowedEndpoint(string? endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && uri.IsDefaultPort
           && AllowedHostSuffixes.Any(s => uri.Host.Equals(s, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));

    public async Task<PushResult> SendAsync(PushMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var subscriptions = await store.GetAllAsync();
        if (subscriptions.Count == 0)
        {
            return new PushResult(0, 0, 0);
        }

        var keys = await store.GetVapidKeysAsync();
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        var subject = Subject();
        int sent = 0, failed = 0, removed = 0;
        foreach (var sub in subscriptions)
        {
            if (!IsAllowedEndpoint(sub.Endpoint))
            {
                await store.RemoveAsync(sub.Endpoint);
                removed++;
                continue;
            }

            var endpoint = new Uri(sub.Endpoint);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.TryAddWithoutValidation("Authorization", WebPushCrypto.VapidAuthorization(endpoint, subject, keys, time.GetUtcNow()));
            request.Headers.Add("TTL", "14400");
            request.Headers.Add("Urgency", "normal");
            if (message.Tag is not null)
            {
                request.Headers.Add("Topic", TopicOf(message.Tag));
            }

            request.Content = new ByteArrayContent(WebPushCrypto.Encrypt(payload, sub.P256dh, sub.Auth));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            request.Content.Headers.ContentEncoding.Add("aes128gcm");
            try
            {
                using var response = await http.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    sent++;
                }
                else if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    await store.RemoveAsync(sub.Endpoint);
                    removed++;
                }
                else
                {
                    failed++;
                    logger.LogWarning("Push an {Host} fehlgeschlagen: HTTP {Status}", endpoint.Host, (int)response.StatusCode);
                }
            }
            catch (HttpRequestException ex)
            {
                failed++;
                logger.LogWarning("Push an {Host} nicht möglich: {Error}", endpoint.Host, ex.HttpRequestError);
            }
        }

        return new PushResult(sent, failed, removed);
    }

    /// <summary>Absender für VAPID: die feste Adresse des Dashboards (https), sonst ein neutraler Platzhalter.</summary>
    private string Subject()
        => Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            ? u.GetLeftPart(UriPartial.Authority)
            : "https://localhost";

    /// <summary>Topic-Header: höchstens 32 Zeichen aus dem base64url-Alphabet (ersetzt ältere Nachricht gleichen Themas).</summary>
    private static string TopicOf(string tag)
    {
        var clean = new string(tag.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return clean.Length > 32 ? clean[..32] : clean;
    }
}

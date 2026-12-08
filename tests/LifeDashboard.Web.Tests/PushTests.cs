using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Web;
using LifeDashboard.Web.Push;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LifeDashboard.Web.Tests;

/// <summary>Speicher im Arbeitsspeicher statt secrets.dat.</summary>
internal sealed class MemoryTokenStore : ISecureTokenStore
{
    public Dictionary<string, string> Values { get; } = [];

    public Task<string?> GetAsync(string key) => Task.FromResult(Values.TryGetValue(key, out var v) ? v : null);

    public Task SetAsync(string key, string value)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key)
    {
        Values.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>Simuliertes Gerät (Browser): eigener Schlüssel und Geheimnis wie bei PushManager.subscribe().</summary>
internal sealed class FakeBrowser : IDisposable
{
    public ECDiffieHellman Key { get; } = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

    public byte[] AuthSecret { get; } = RandomNumberGenerator.GetBytes(16);

    public string P256dh => PushBase64.Encode([0x04, .. Key.ExportParameters(false).Q.X!, .. Key.ExportParameters(false).Q.Y!]);

    public string Auth => PushBase64.Encode(AuthSecret);

    public PushSubscriptionInfo Subscription(string endpoint) => new(endpoint, P256dh, Auth, "Test", DateTimeOffset.UnixEpoch);

    /// <summary>Entschlüsselt wie der Browser (RFC 8291, Empfängerseite) und liefert die Nutzlast.</summary>
    public byte[] Decrypt(byte[] body)
    {
        var salt = body[..16];
        var rs = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16, 4));
        rs.Should().Be(4096);
        var idLength = body[20];
        var asPublic = body[21..(21 + idLength)];
        var cipher = body[(21 + idLength)..^16];
        var tag = body[^16..];

        using var server = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..65] },
        });
        var secret = Key.DeriveRawSecretAgreement(server.PublicKey);
        var uaPublic = PushBase64.Decode(P256dh);
        byte[] keyInfo = [.. "WebPush: info\0"u8, .. uaPublic, .. asPublic];
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, AuthSecret, keyInfo);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(cek, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        plain[^1].Should().Be(0x02, "letzter Datensatz endet mit dem Trennzeichen 0x02");
        return plain[..^1];
    }

    public void Dispose() => Key.Dispose();
}

public sealed class WebPushCryptoTests
{
    [Fact]
    public void Encrypted_payload_decrypts_on_the_device()
    {
        using var browser = new FakeBrowser();
        var payload = Encoding.UTF8.GetBytes("{\"title\":\"Digest\",\"body\":\"Börsen schließen höher\"}");

        var body = WebPushCrypto.Encrypt(payload, browser.P256dh, browser.Auth);

        browser.Decrypt(body).Should().Equal(payload);
    }

    [Fact]
    public void Each_message_uses_a_new_salt_and_key()
    {
        using var browser = new FakeBrowser();
        var a = WebPushCrypto.Encrypt("x"u8, browser.P256dh, browser.Auth);
        var b = WebPushCrypto.Encrypt("x"u8, browser.P256dh, browser.Auth);

        a.Should().NotEqual(b);
    }

    [Fact]
    public void Invalid_subscription_keys_are_rejected()
    {
        var act = () => WebPushCrypto.Encrypt("x"u8, PushBase64.Encode(new byte[10]), PushBase64.Encode(new byte[16]));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Vapid_token_is_signed_for_the_push_service()
    {
        var keys = VapidKeys.Create();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        var header = WebPushCrypto.VapidAuthorization(new Uri("https://web.push.apple.com/QWx0ZXI"), "https://dashboard.example", keys, now);

        header.Should().StartWith("vapid t=").And.EndWith($", k={keys.PublicKey}");
        var jwt = header["vapid t=".Length..header.IndexOf(", k=", StringComparison.Ordinal)];
        var parts = jwt.Split('.');
        parts.Should().HaveCount(3);

        using var claims = JsonDocument.Parse(PushBase64.Decode(parts[1]));
        claims.RootElement.GetProperty("aud").GetString().Should().Be("https://web.push.apple.com");
        claims.RootElement.GetProperty("sub").GetString().Should().Be("https://dashboard.example");
        claims.RootElement.GetProperty("exp").GetInt64().Should().Be(now.AddHours(12).ToUnixTimeSeconds());

        var q = PushBase64.Decode(keys.PublicKey);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q[1..33], Y = q[33..65] } });
        verifier.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), PushBase64.Decode(parts[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            .Should().BeTrue();
    }

    [Theory]
    [InlineData("https://web.push.apple.com/QWx0", true)]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/x", true)]
    [InlineData("https://db5p.notify.windows.com/w/?token=x", true)]
    [InlineData("http://web.push.apple.com/x", false)]
    [InlineData("https://web.push.apple.com:8443/x", false)]
    [InlineData("https://evil-push.apple.com.example.org/x", false)]
    [InlineData("https://192.168.0.10/x", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData(null, false)]
    public void Only_known_push_services_are_allowed(string? endpoint, bool allowed)
        => WebPushSender.IsAllowedEndpoint(endpoint).Should().Be(allowed);

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "iPhone · Safari")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36 Edg/140.0", "Windows · Edge")]
    [InlineData("", "Gerät")]
    public void Device_name_comes_from_the_user_agent(string userAgent, string expected)
        => PushEndpoints.DeviceName(userAgent).Should().Be(expected);
}

public sealed class PushSubscriptionStoreTests
{
    [Fact]
    public async Task Vapid_keys_are_created_once_and_kept()
    {
        var store = new PushSubscriptionStore(new MemoryTokenStore());

        var first = await store.GetVapidKeysAsync();
        var second = await store.GetVapidKeysAsync();

        second.Should().Be(first);
        PushBase64.Decode(first.PublicKey).Should().HaveCount(65);
    }

    [Fact]
    public async Task Same_endpoint_replaces_and_remove_deletes()
    {
        var tokens = new MemoryTokenStore();
        var store = new PushSubscriptionStore(tokens);
        using var browser = new FakeBrowser();

        await store.AddAsync(browser.Subscription("https://web.push.apple.com/a"));
        await store.AddAsync(browser.Subscription("https://web.push.apple.com/a") with { Device = "Neu" });
        await store.AddAsync(browser.Subscription("https://fcm.googleapis.com/b"));

        (await store.GetAllAsync()).Should().HaveCount(2).And.Contain(s => s.Device == "Neu");
        (await store.RemoveAsync("https://web.push.apple.com/a")).Should().BeTrue();
        (await store.RemoveAsync("https://fcm.googleapis.com/b")).Should().BeTrue();
        (await store.GetAllAsync()).Should().BeEmpty();
        tokens.Values.Should().NotContainKey(PushSubscriptionStore.SubscriptionsKey);
    }
}

public sealed class WebPushSenderTests
{
    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpStatusCode> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, byte[] Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request, await request.Content!.ReadAsByteArrayAsync(cancellationToken)));
            return new HttpResponseMessage(respond(request));
        }
    }

    [Fact]
    public async Task Sends_encrypted_message_and_drops_expired_subscriptions()
    {
        var store = new PushSubscriptionStore(new MemoryTokenStore());
        using var phone = new FakeBrowser();
        using var oldPc = new FakeBrowser();
        await store.AddAsync(phone.Subscription("https://web.push.apple.com/phone"));
        await store.AddAsync(oldPc.Subscription("https://fcm.googleapis.com/gone"));
        var handler = new RecordingHandler(r => r.RequestUri!.Host == "fcm.googleapis.com" ? HttpStatusCode.Gone : HttpStatusCode.Created);
        var sender = new WebPushSender(
            new HttpClient(handler),
            store,
            Options.Create(new WebOptions { PublicBaseUrl = "https://dashboard.example" }),
            TimeProvider.System,
            NullLogger<WebPushSender>.Instance);

        var result = await sender.SendAsync(new PushMessage("Digest", "3 Termine heute", "/digest", "digest"));

        result.Should().Be(new PushResult(Sent: 1, Failed: 0, Removed: 1));
        (await store.GetAllAsync()).Should().ContainSingle(s => s.Endpoint == "https://web.push.apple.com/phone");

        var (request, body) = handler.Requests.Single(r => r.Request.RequestUri!.Host == "web.push.apple.com");
        request.Headers.GetValues("Authorization").Single().Should().StartWith("vapid t=");
        request.Headers.GetValues("TTL").Single().Should().Be("14400");
        request.Headers.GetValues("Topic").Single().Should().Be("digest");
        request.Content!.Headers.ContentEncoding.Should().Equal("aes128gcm");
        using var json = JsonDocument.Parse(phone.Decrypt(body));
        json.RootElement.GetProperty("title").GetString().Should().Be("Digest");
        json.RootElement.GetProperty("url").GetString().Should().Be("/digest");
    }

    [Fact]
    public async Task Without_devices_nothing_is_sent()
    {
        var handler = new RecordingHandler(_ => HttpStatusCode.Created);
        var sender = new WebPushSender(new HttpClient(handler), new PushSubscriptionStore(new MemoryTokenStore()),
            Options.Create(new WebOptions()), TimeProvider.System, NullLogger<WebPushSender>.Instance);

        (await sender.SendAsync(new PushMessage("x", "y"))).Should().Be(new PushResult(0, 0, 0));
        handler.Requests.Should().BeEmpty();
    }
}

public sealed class PushEndpointTests : IDisposable
{
    private readonly DashboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Theory]
    [InlineData("/sw.js")]
    [InlineData("/js/pwa.js")]
    [InlineData("/manifest.webmanifest")]
    [InlineData("/app-icons/icon-192.png")]
    public async Task App_files_load_without_login(string path)
    {
        var response = await factory.Client().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Push_endpoints_require_login()
    {
        var client = factory.Client();

        (await client.GetAsync("/push/schluessel")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await client.PostAsJsonAsync("/push/abo", new { endpoint = "https://web.push.apple.com/x" })).StatusCode.Should().BeOneOf(HttpStatusCode.Redirect, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Device_can_subscribe_and_unsubscribe()
    {
        var client = await factory.SignedInClientAsync();
        using var browser = new FakeBrowser();
        var key = await client.GetStringAsync("/push/schluessel");
        PushBase64.Decode(key).Should().HaveCount(65);

        var subscribe = await client.PostAsJsonAsync("/push/abo", new
        {
            endpoint = "https://web.push.apple.com/geraet",
            keys = new { p256dh = browser.P256dh, auth = browser.Auth },
        });

        subscribe.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var store = factory.UserServices().GetRequiredService<PushSubscriptionStore>();
        (await store.GetAllAsync()).Should().ContainSingle(s => s.Endpoint == "https://web.push.apple.com/geraet");

        (await client.PostAsJsonAsync("/push/abo/entfernen", new { endpoint = "https://web.push.apple.com/geraet" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await store.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Unknown_push_service_or_bad_keys_are_rejected()
    {
        var client = await factory.SignedInClientAsync();
        using var browser = new FakeBrowser();

        (await client.PostAsJsonAsync("/push/abo", new { endpoint = "https://attacker.example/x", keys = new { p256dh = browser.P256dh, auth = browser.Auth } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/push/abo", new { endpoint = "https://web.push.apple.com/x", keys = new { p256dh = "kaputt", auth = browser.Auth } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

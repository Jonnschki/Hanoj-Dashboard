using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LifeDashboard.Web.Push;

/// <summary>Schlüsselpaar für VAPID (P-256). Öffentlicher Schlüssel unkomprimiert (65 Bytes), base64url.</summary>
public sealed record VapidKeys(string PublicKey, string PrivateKey)
{
    /// <summary>Erzeugt ein neues Schlüsselpaar.</summary>
    public static VapidKeys Create()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdsa.ExportParameters(includePrivateParameters: true);
        return new VapidKeys(PushBase64.Encode(PublicPoint(p.Q)), PushBase64.Encode(p.D!));
    }

    internal ECDsa ToEcdsa()
    {
        var q = PushBase64.Decode(PublicKey);
        return ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = q[1..33], Y = q[33..65] },
            D = PushBase64.Decode(PrivateKey),
        });
    }

    internal static byte[] PublicPoint(ECPoint q) => [0x04, .. q.X!, .. q.Y!];
}

/// <summary>
/// Web Push ohne Fremdbibliothek: Verschlüsselung nach RFC 8291 (aes128gcm, RFC 8188) und
/// VAPID-Anmeldung nach RFC 8292 (JWT mit ES256).
/// </summary>
public static class WebPushCrypto
{
    private const int RecordSize = 4096;

    /// <summary>Verschlüsselt die Nutzlast für ein Abo (p256dh = öffentlicher Schlüssel des Browsers, auth = Geheimnis).</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> payload, string p256dh, string auth)
        => Encrypt(payload, p256dh, auth, ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), RandomNumberGenerator.GetBytes(16));

    /// <summary>Wie <see cref="Encrypt(ReadOnlySpan{byte}, string, string)"/>, mit vorgegebenem Server-Schlüssel und Salt (Tests).</summary>
    internal static byte[] Encrypt(ReadOnlySpan<byte> payload, string p256dh, string auth, ECDiffieHellman serverKey, byte[] salt)
    {
        using (serverKey)
        {
            var uaPublic = PushBase64.Decode(p256dh);
            var authSecret = PushBase64.Decode(auth);
            if (uaPublic.Length != 65 || uaPublic[0] != 0x04 || authSecret.Length != 16)
            {
                throw new ArgumentException("Ungültige Schlüssel im Push-Abo.");
            }

            using var ua = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..65] },
            });
            var asPublic = VapidKeys.PublicPoint(serverKey.ExportParameters(false).Q);
            var ecdhSecret = serverKey.DeriveRawSecretAgreement(ua.PublicKey);

            byte[] keyInfo = [.. "WebPush: info\0"u8, .. uaPublic, .. asPublic];
            var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdhSecret, 32, authSecret, keyInfo);
            var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
            var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

            // Ein einziger Datensatz: Nutzlast + Trennzeichen 0x02 (letzter Datensatz), keine Auffüllung.
            if (payload.Length + 1 + 16 > RecordSize)
            {
                throw new ArgumentException("Nachricht zu groß für Web Push.");
            }

            byte[] plain = [.. payload, 0x02];
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(cek, 16))
            {
                aes.Encrypt(nonce, plain, cipher, tag);
            }

            var body = new byte[16 + 4 + 1 + asPublic.Length + cipher.Length + tag.Length];
            var span = body.AsSpan();
            salt.CopyTo(span);
            BinaryPrimitives.WriteUInt32BigEndian(span[16..], RecordSize);
            span[20] = (byte)asPublic.Length;
            asPublic.CopyTo(span[21..]);
            cipher.CopyTo(span[(21 + asPublic.Length)..]);
            tag.CopyTo(span[(21 + asPublic.Length + cipher.Length)..]);
            return body;
        }
    }

    /// <summary>Wert für den Authorization-Header: "vapid t=&lt;JWT&gt;, k=&lt;öffentlicher Schlüssel&gt;".</summary>
    public static string VapidAuthorization(Uri endpoint, string subject, VapidKeys keys, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(keys);
        var header = PushBase64.Encode(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        var claims = PushBase64.Encode(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = endpoint.GetLeftPart(UriPartial.Authority),
            ["exp"] = now.AddHours(12).ToUnixTimeSeconds(),
            ["sub"] = subject,
        }));
        var signingInput = $"{header}.{claims}";
        using var ecdsa = keys.ToEcdsa();
        // IEEE P1363 (r||s, 64 Bytes) ist das Format, das JWT/ES256 verlangt.
        var signature = ecdsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signingInput}.{PushBase64.Encode(signature)}, k={keys.PublicKey}";
    }
}

/// <summary>base64url ohne Auffüllung (wie im Browser: PushSubscription.toJSON()).</summary>
public static class PushBase64
{
    public static string Encode(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var s = value.Trim().Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '=');
        return Convert.FromBase64String(s);
    }
}

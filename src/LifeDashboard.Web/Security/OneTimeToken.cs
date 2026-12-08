using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace LifeDashboard.Web.Security;

/// <summary>
/// Geheimwerte für Links in Mails (Konto bestätigen, Passwort zurücksetzen). Gespeichert wird nur der Hash,
/// verglichen in konstanter Zeit.
/// </summary>
public static class OneTimeToken
{
    /// <summary>Zufälliger, URL-tauglicher Geheimwert (256 Bit).</summary>
    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>SHA-256 des Geheimwerts (hex).</summary>
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Vergleicht in konstanter Zeit.</summary>
    public static bool Matches(string? token, string? storedHash)
        => !string.IsNullOrEmpty(token) && token.Length <= 100 && storedHash is not null
           && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(storedHash));

    /// <summary>Einfache Prüfung einer E-Mail-Adresse (ein @, Domain mit Punkt, keine Leerzeichen oder Anzeigenamen).</summary>
    public static bool IsAddress(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 254
           && !value.Any(char.IsWhiteSpace)
           && MailAddress.TryCreate(value, out var parsed)
           && string.Equals(parsed.Address, value, StringComparison.Ordinal)
           && parsed.Host.Contains('.', StringComparison.Ordinal);
}

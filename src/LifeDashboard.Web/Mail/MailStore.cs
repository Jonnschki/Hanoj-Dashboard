using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;

namespace LifeDashboard.Web.Mail;

/// <summary>Bot-Postfach (aus <see cref="MailOptions"/>), über das der Bot verschickt.</summary>
/// <param name="Host">SMTP-Server, z. B. smtp.gmail.com.</param>
/// <param name="Port">587 (STARTTLS) oder 465 (TLS).</param>
/// <param name="UserName">Anmeldename = Absenderadresse.</param>
/// <param name="Password">Passwort bzw. App-Passwort.</param>
/// <param name="FromName">Angezeigter Absendername.</param>
public sealed record SmtpSettings(string Host, int Port, string UserName, string Password, string FromName);

/// <summary>Empfängeradresse mit Bestätigungsstand. Vom Bestätigungslink wird nur der Hash gespeichert.</summary>
public sealed record MailRecipient(string Address, bool Confirmed, string? TokenHash, DateTimeOffset? ExpiresUtc);

/// <summary>
/// Empfänger des E-Mail-Bots, verschlüsselt im <see cref="ISecureTokenStore"/> (secrets.dat). Nie in SQLite oder Logs.
/// </summary>
public sealed class MailStore(ISecureTokenStore store, IClock clock)
{
    internal const string RecipientKey = "mail.recipient";

    /// <summary>So lange gilt ein Bestätigungslink.</summary>
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromHours(24);

    public Task<MailRecipient?> GetRecipientAsync() => ReadAsync<MailRecipient>(RecipientKey);

    /// <summary>
    /// Merkt eine (neue) Empfängeradresse als unbestätigt und liefert den geheimen Teil des Bestätigungslinks.
    /// </summary>
    public async Task<Result<string>> StartConfirmationAsync(string? address)
    {
        var to = (address ?? string.Empty).Trim();
        if (!IsAddress(to))
        {
            return Result<string>.Failure(new Error("mail.address", "Bitte eine gültige E-Mail-Adresse eingeben."));
        }

        var token = NewToken();
        await WriteAsync(RecipientKey, new MailRecipient(to, false, HashToken(token), clock.UtcNow + ConfirmationLifetime)).ConfigureAwait(false);
        return Result<string>.Success(token);
    }

    /// <summary>Bestätigt die Adresse, wenn der Link stimmt und noch gilt. Ein Link funktioniert nur einmal.</summary>
    public async Task<Result<string>> ConfirmAsync(string? token)
    {
        var recipient = await GetRecipientAsync().ConfigureAwait(false);
        if (recipient is null || (recipient.Confirmed && recipient.TokenHash is null))
        {
            return Result<string>.Failure(new Error("mail.confirm", recipient?.Confirmed == true ? "Die Adresse ist schon bestätigt." : "Kein Bestätigungslink offen."));
        }

        if (!TokenMatches(token, recipient.TokenHash))
        {
            return Result<string>.Failure(new Error("mail.confirm", "Der Bestätigungslink passt nicht (neuere Mail angefordert?)."));
        }

        if (recipient.ExpiresUtc is not { } expires || clock.UtcNow > expires)
        {
            return Result<string>.Failure(new Error("mail.confirm", "Der Bestätigungslink ist abgelaufen. Unter Einstellungen eine neue Mail anfordern."));
        }

        await WriteAsync(RecipientKey, recipient with { Confirmed = true, TokenHash = null, ExpiresUtc = null }).ConfigureAwait(false);
        return Result<string>.Success(recipient.Address);
    }

    /// <summary>Empfänger entfernen (Bot schickt dann nichts mehr).</summary>
    public Task RemoveRecipientAsync() => store.RemoveAsync(RecipientKey);

    /// <summary>Einfache Prüfung einer E-Mail-Adresse (ein @, Domain mit Punkt, keine Leerzeichen oder Anzeigenamen).</summary>
    public static bool IsAddress(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 254
           && !value.Any(char.IsWhiteSpace)
           && MailAddress.TryCreate(value, out var parsed)
           && string.Equals(parsed.Address, value, StringComparison.Ordinal)
           && parsed.Host.Contains('.', StringComparison.Ordinal);

    /// <summary>Zufälliger, URL-tauglicher Geheimwert für Links (256 Bit).</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Gespeichert wird nur der Hash eines Link-Geheimwerts.</summary>
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Vergleicht in konstanter Zeit.</summary>
    public static bool TokenMatches(string? token, string? storedHash)
        => !string.IsNullOrEmpty(token) && storedHash is not null
           && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashToken(token)), Encoding.ASCII.GetBytes(storedHash));

    private async Task<T?> ReadAsync<T>(string key)
        where T : class
    {
        var json = await store.GetAsync(key).ConfigureAwait(false);
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Task WriteAsync<T>(string key, T value) => store.SetAsync(key, JsonSerializer.Serialize(value));
}

using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;

namespace LifeDashboard.Web.Mail;

/// <summary>Postfach, über das der Bot verschickt (eigenes Postfach nur für den Bot, z. B. ein neues Gmail-Konto).</summary>
/// <param name="Host">SMTP-Server, z. B. smtp.gmail.com.</param>
/// <param name="Port">587 (STARTTLS) oder 465 (TLS).</param>
/// <param name="UserName">Anmeldename = Absenderadresse.</param>
/// <param name="Password">Passwort bzw. App-Passwort.</param>
/// <param name="FromName">Angezeigter Absendername.</param>
public sealed record SmtpSettings(string Host, int Port, string UserName, string Password, string FromName);

/// <summary>Empfängeradresse mit Bestätigungsstand. Vom Bestätigungslink wird nur der Hash gespeichert.</summary>
public sealed record MailRecipient(string Address, bool Confirmed, string? TokenHash, DateTimeOffset? ExpiresUtc);

/// <summary>
/// Zugangsdaten und Empfänger des E-Mail-Bots, verschlüsselt im <see cref="ISecureTokenStore"/> (secrets.dat).
/// Nie in SQLite oder Logs.
/// </summary>
public sealed class MailStore(ISecureTokenStore store, IClock clock)
{
    internal const string SmtpKey = "mail.smtp";
    internal const string RecipientKey = "mail.recipient";

    /// <summary>So lange gilt ein Bestätigungslink.</summary>
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromHours(24);

    public Task<SmtpSettings?> GetSmtpAsync() => ReadAsync<SmtpSettings>(SmtpKey);

    public Task<MailRecipient?> GetRecipientAsync() => ReadAsync<MailRecipient>(RecipientKey);

    /// <summary>Prüft und speichert das Bot-Postfach. Leeres Passwort = bisheriges behalten.</summary>
    public async Task<Result> SaveSmtpAsync(string? host, int port, string? userName, string? password, string? fromName)
    {
        var h = (host ?? string.Empty).Trim();
        var user = (userName ?? string.Empty).Trim();
        var pw = (password ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal); // Google zeigt App-Passwörter in Vierergruppen
        if (h.Length == 0 || h.Contains(' ', StringComparison.Ordinal) || h.Contains('/', StringComparison.Ordinal))
        {
            return Failure("mail.host", "SMTP-Server angeben, z. B. smtp.gmail.com.");
        }

        if (port is < 1 or > 65535)
        {
            return Failure("mail.port", "Port zwischen 1 und 65535 angeben (Gmail: 587).");
        }

        if (!IsAddress(user))
        {
            return Failure("mail.user", "Als Benutzer die E-Mail-Adresse des Bot-Postfachs angeben.");
        }

        if (pw.Length == 0)
        {
            pw = (await GetSmtpAsync().ConfigureAwait(false))?.Password ?? string.Empty;
            if (pw.Length == 0)
            {
                return Failure("mail.password", "Passwort bzw. App-Passwort des Bot-Postfachs angeben.");
            }
        }

        var name = string.IsNullOrWhiteSpace(fromName) ? "Life Dashboard" : fromName.Trim();
        await WriteAsync(SmtpKey, new SmtpSettings(h, port, user, pw, name)).ConfigureAwait(false);
        return Result.Success();
    }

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

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await WriteAsync(RecipientKey, new MailRecipient(to, false, Hash(token), clock.UtcNow + ConfirmationLifetime)).ConfigureAwait(false);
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

        if (string.IsNullOrEmpty(token) || recipient.TokenHash is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(recipient.TokenHash)))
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

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static Result Failure(string code, string message) => Result.Failure(new Error(code, message));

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

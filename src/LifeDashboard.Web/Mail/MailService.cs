using System.Net.Sockets;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Web.Services;
using LifeDashboard.Web.Users;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace LifeDashboard.Web.Mail;

/// <summary>
/// Versand über das Bot-Postfach aus der .env. Gemeinsam für alle Benutzer (Konto-Mails und Digest).
/// App-Logs enthalten nie Adressen oder Inhalte; jeder Versuch landet im <see cref="MailLog"/> (nur für Admins sichtbar).
/// </summary>
public sealed class MailSender(IMailTransport transport, MailLog log, IOptions<WebOptions> options, IOptions<MailOptions> mailOptions, ILogger<MailSender> logger)
{
    /// <summary>Bot-Postfach aus der Server-Konfiguration (.env) oder null.</summary>
    public SmtpSettings? Smtp => mailOptions.Value.ToSettings();

    /// <summary>Basisadresse für Links: feste Adresse (Tailscale), sonst die gerade aufgerufene.</summary>
    public Uri BaseUri(Uri? fallback)
    {
        var configured = Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var b) ? b : fallback ?? new Uri("http://localhost/");
        var text = configured.GetLeftPart(UriPartial.Path);
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    /// <summary>Feste Adresse der App (für Links in automatischen Mails) oder null.</summary>
    public Uri? PublicBaseUri => Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var b) ? BaseUri(b) : null;

    public async Task<Result> SendAsync(string to, MailContent mail, string kind, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mail);
        var entry = new MailLogEntry { SentUtc = DateTime.UtcNow, Kind = kind, Recipient = to, Subject = mail.Subject };
        if (Smtp is not { } smtp)
        {
            entry.Status = MailLog.NotConfigured;
            await WriteLogAsync(entry).ConfigureAwait(false);
            return NotConfigured();
        }

        entry.Server = $"{smtp.Host}:{smtp.Port} als {smtp.UserName}";
        Result result;
        try
        {
            using var message = new MimeMessage();
            message.From.Add(new MailboxAddress(smtp.FromName, smtp.UserName));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = mail.Subject;
            message.Body = new BodyBuilder { HtmlBody = mail.Html, TextBody = mail.Text }.ToMessageBody();

            await transport.SendAsync(smtp, message, ct).ConfigureAwait(false);
            logger.LogInformation("Mail verschickt: {Kind}", kind);
            entry.Status = MailLog.Sent;
            result = Result.Success();
        }
        catch (AuthenticationException ex)
        {
            logger.LogWarning("Mail {Kind}: Anmeldung am Bot-Postfach abgelehnt", kind);
            entry.Status = MailLog.Failed;
            entry.Error = $"Anmeldung abgelehnt: {ex.Message}";
            result = Failure("Das Bot-Postfach hat die Anmeldung abgelehnt (Adresse/Passwort). GMX/WEB.DE: in den Postfach-Einstellungen „POP3/IMAP-Abruf“ erlauben. Gmail: App-Passwort verwenden.");
        }
        catch (Exception ex) when (ex is SmtpCommandException or SmtpProtocolException or ServiceNotConnectedException or ServiceNotAuthenticatedException
                                   or SslHandshakeException or SocketException or IOException or TimeoutException or OperationCanceledException or ParseException)
        {
            logger.LogWarning("Mail {Kind} fehlgeschlagen: {Type}", kind, ex.GetType().Name);
            entry.Status = MailLog.Failed;
            entry.Error = $"{ex.GetType().Name}: {ex.Message}";
            result = Failure($"Mail konnte nicht verschickt werden ({ex.GetType().Name}: {ex.Message})");
        }

        await WriteLogAsync(entry).ConfigureAwait(false);
        return result;
    }

    /// <summary>Protokoll darf den Versand nie verhindern.</summary>
    private async Task WriteLogAsync(MailLogEntry entry)
    {
        try
        {
            await log.AddAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SQLite.SQLiteException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Mail-Protokoll konnte nicht geschrieben werden: {Type}", ex.GetType().Name);
        }
    }

    public static Result NotConfigured() => Failure("Der E-Mail-Bot ist am Server noch nicht eingerichtet (MAIL_HOST, MAIL_USER, MAIL_PASSWORD in der .env).");

    private static Result Failure(string message) => Result.Failure(new Error("mail", message));
}

/// <summary>Stand des E-Mail-Bots für die Einstellungen.</summary>
/// <param name="Smtp">Bot-Postfach aus der .env (Passwort nie anzeigen!) oder null.</param>
/// <param name="Address">Bestätigte Adresse des Kontos (an die der Bot schreibt).</param>
public sealed record MailStatus(SmtpSettings? Smtp, string Address)
{
    /// <summary>Darf der Bot verschicken? Die Kontoadresse ist mit der Registrierung bestätigt.</summary>
    public bool IsReady => Smtp is not null;
}

/// <summary>E-Mail-Bot eines Benutzers: schreibt an die bestätigte Adresse seines Kontos.</summary>
public sealed class MailService(MailSender sender, UserIdentity user, IClock clock)
{
    public SmtpSettings? Smtp => sender.Smtp;

    public Task<MailStatus> GetStatusAsync() => Task.FromResult(new MailStatus(sender.Smtp, user.Email));

    /// <summary>Testnachricht an die Kontoadresse.</summary>
    public Task<Result> SendTestAsync(CancellationToken ct = default)
    {
        var local = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone);
        return sender.SendAsync(user.Email, MailTemplates.Test(local), "Test", ct);
    }

    /// <summary>Wochenrückblick an die Kontoadresse.</summary>
    public Task<Result> SendWeeklyReviewAsync(WeeklyReview review, CancellationToken ct = default)
        => sender.SendAsync(user.Email, MailTemplates.WeeklyReview(review, sender.PublicBaseUri), "Wochenrückblick", ct);

    /// <summary>Daily Digest an die Kontoadresse.</summary>
    public Task<Result> SendDigestAsync(DigestContent content, string title, CancellationToken ct = default)
        => sender.SendAsync(user.Email, MailTemplates.Digest(content, title, sender.PublicBaseUri), "Digest", ct);
}

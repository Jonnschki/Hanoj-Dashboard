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
/// Logs enthalten nie Adressen oder Inhalte.
/// </summary>
public sealed class MailSender(IMailTransport transport, IOptions<WebOptions> options, IOptions<MailOptions> mailOptions, ILogger<MailSender> logger)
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
        if (Smtp is not { } smtp)
        {
            return NotConfigured();
        }

        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(smtp.FromName, smtp.UserName));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = mail.Subject;
        message.Body = new BodyBuilder { HtmlBody = mail.Html, TextBody = mail.Text }.ToMessageBody();

        try
        {
            await transport.SendAsync(smtp, message, ct).ConfigureAwait(false);
            logger.LogInformation("Mail verschickt: {Kind}", kind);
            return Result.Success();
        }
        catch (AuthenticationException)
        {
            logger.LogWarning("Mail {Kind}: Anmeldung am Bot-Postfach abgelehnt", kind);
            return Failure("Das Bot-Postfach hat die Anmeldung abgelehnt. Bei Gmail ein App-Passwort verwenden (nicht das normale Passwort).");
        }
        catch (Exception ex) when (ex is SmtpCommandException or SmtpProtocolException or ServiceNotConnectedException or ServiceNotAuthenticatedException
                                   or SslHandshakeException or SocketException or IOException or TimeoutException or OperationCanceledException or ParseException)
        {
            logger.LogWarning("Mail {Kind} fehlgeschlagen: {Type}", kind, ex.GetType().Name);
            return Failure($"Mail konnte nicht verschickt werden ({ex.GetType().Name}). SMTP-Server und Port prüfen.");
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

    /// <summary>Daily Digest an die Kontoadresse.</summary>
    public Task<Result> SendDigestAsync(DigestContent content, string title, CancellationToken ct = default)
        => sender.SendAsync(user.Email, MailTemplates.Digest(content, title, sender.PublicBaseUri), "Digest", ct);
}

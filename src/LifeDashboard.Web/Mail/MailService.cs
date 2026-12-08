using System.Net.Sockets;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Web.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace LifeDashboard.Web.Mail;

/// <summary>Stand des E-Mail-Bots für die Einstellungen.</summary>
/// <param name="Smtp">Bot-Postfach aus der .env (Passwort nie anzeigen!) oder null.</param>
/// <param name="Recipient">Empfänger oder null.</param>
public sealed record MailStatus(SmtpSettings? Smtp, MailRecipient? Recipient)
{
    /// <summary>Darf der Bot verschicken (Postfach eingerichtet, Empfänger bestätigt)?</summary>
    public bool IsReady => Smtp is not null && Recipient is { Confirmed: true };
}

/// <summary>
/// E-Mail-Bot: läuft auf dem eigenen Server und verschickt über ein eigenes Bot-Postfach (SMTP).
/// Erst nach bestätigter Empfängeradresse gehen Nachrichten raus (außer der Bestätigungsmail selbst).
/// Logs enthalten nie Adressen oder Inhalte.
/// </summary>
public sealed class MailService(MailStore store, IMailTransport transport, IClock clock, IOptions<WebOptions> options, IOptions<MailOptions> mailOptions, ILogger<MailService> logger)
{
    /// <summary>Bot-Postfach aus der Server-Konfiguration (.env) oder null.</summary>
    public SmtpSettings? Smtp => mailOptions.Value.ToSettings();

    public async Task<MailStatus> GetStatusAsync()
        => new(Smtp, await store.GetRecipientAsync().ConfigureAwait(false));

    /// <summary>Schickt den Bestätigungslink an die (neue) Adresse.</summary>
    public async Task<Result> SendConfirmationAsync(string? address, Uri requestBase, CancellationToken ct = default)
    {
        if (Smtp is not { } smtp)
        {
            return NotConfigured();
        }

        var token = await store.StartConfirmationAsync(address).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Result.Failure(token.Error);
        }

        var link = new Uri(BaseUri(requestBase), $"email/bestaetigen?token={Uri.EscapeDataString(token.Value)}");
        var recipient = (await store.GetRecipientAsync().ConfigureAwait(false))!;
        return await SendAsync(smtp, recipient.Address, MailTemplates.Confirmation(link), "Bestätigung", ct).ConfigureAwait(false);
    }

    /// <summary>Bestätigungslink aus der Mail einlösen.</summary>
    public Task<Result<string>> ConfirmAsync(string? token) => store.ConfirmAsync(token);

    /// <summary>Testnachricht an die bestätigte Adresse.</summary>
    public async Task<Result> SendTestAsync(CancellationToken ct = default)
    {
        var status = await GetStatusAsync().ConfigureAwait(false);
        if (!status.IsReady)
        {
            return NotReady(status);
        }

        var local = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone);
        return await SendAsync(status.Smtp!, status.Recipient!.Address, MailTemplates.Test(local), "Test", ct).ConfigureAwait(false);
    }

    /// <summary>Daily Digest an die bestätigte Adresse.</summary>
    public async Task<Result> SendDigestAsync(DigestContent content, string title, CancellationToken ct = default)
    {
        var status = await GetStatusAsync().ConfigureAwait(false);
        if (!status.IsReady)
        {
            return NotReady(status);
        }

        var dashboard = Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var b) ? BaseUri(b) : null;
        return await SendAsync(status.Smtp!, status.Recipient!.Address, MailTemplates.Digest(content, title, dashboard), "Digest", ct).ConfigureAwait(false);
    }

    /// <summary>Basisadresse für Links: feste Adresse (Tailscale), sonst die gerade aufgerufene.</summary>
    private Uri BaseUri(Uri fallback)
    {
        var configured = Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var b) ? b : fallback;
        var text = configured.GetLeftPart(UriPartial.Path);
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    private async Task<Result> SendAsync(SmtpSettings smtp, string to, MailContent mail, string kind, CancellationToken ct)
    {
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
                                   or SslHandshakeException or SocketException or IOException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning("Mail {Kind} fehlgeschlagen: {Type}", kind, ex.GetType().Name);
            return Failure($"Mail konnte nicht verschickt werden ({ex.GetType().Name}). SMTP-Server und Port prüfen.");
        }
    }

    private static Result NotConfigured() => Failure("Der E-Mail-Bot ist am Server noch nicht eingerichtet (MAIL_HOST, MAIL_USER, MAIL_PASSWORD in der .env).");

    private static Result NotReady(MailStatus status) => status.Smtp is null
        ? NotConfigured()
        : Failure("Zuerst eine Empfängeradresse eintragen und per Link bestätigen.");

    private static Result Failure(string message) => Result.Failure(new Error("mail", message));
}

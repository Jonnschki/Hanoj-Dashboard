using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace LifeDashboard.Web.Mail;

/// <summary>Verschickt eine fertige Mail (austauschbar für Tests).</summary>
public interface IMailTransport
{
    Task SendAsync(SmtpSettings smtp, MimeMessage message, CancellationToken ct);
}

/// <summary>
/// Versand per SMTP mit MailKit: Port 465 mit TLS, sonst STARTTLS (Pflicht, außer bei Port 25/1025 für einen
/// lokalen Test-Server). Kennwort wird nie geloggt.
/// </summary>
public sealed class SmtpMailTransport : IMailTransport
{
    public async Task SendAsync(SmtpSettings smtp, MimeMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(smtp);
        var security = smtp.Port switch
        {
            465 => SecureSocketOptions.SslOnConnect,
            25 or 1025 => SecureSocketOptions.StartTlsWhenAvailable,
            _ => SecureSocketOptions.StartTls,
        };

        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(smtp.Host, smtp.Port, security, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(smtp.Password))
        {
            await client.AuthenticateAsync(smtp.UserName, smtp.Password, ct).ConfigureAwait(false);
        }

        await client.SendAsync(message, ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }
}

namespace LifeDashboard.Web.Mail;

/// <summary>
/// Bot-Postfach aus der Server-Konfiguration (.env: MAIL_HOST, MAIL_PORT, MAIL_USER, MAIL_PASSWORD, MAIL_FROM_NAME).
/// Wird einmal am Server eingerichtet und gilt für alle Empfänger.
/// </summary>
public sealed class MailOptions
{
    public const string Section = "Mail";

    /// <summary>SMTP-Server, z. B. smtp.gmail.com. Leer = Bot aus.</summary>
    public string? Host { get; set; }

    /// <summary>587 (STARTTLS) oder 465 (TLS).</summary>
    public int Port { get; set; } = 587;

    /// <summary>Anmeldename = Absenderadresse des Bot-Postfachs.</summary>
    public string? UserName { get; set; }

    /// <summary>Passwort bzw. App-Passwort (Leerzeichen werden entfernt, Google zeigt es in Vierergruppen).</summary>
    public string? Password { get; set; }

    /// <summary>Angezeigter Absendername.</summary>
    public string? FromName { get; set; }

    /// <summary>Gültiges Bot-Postfach oder null (nicht bzw. unvollständig eingerichtet).</summary>
    public SmtpSettings? ToSettings()
    {
        var host = Host?.Trim();
        var user = UserName?.Trim();
        if (string.IsNullOrEmpty(host) || Port is < 1 or > 65535 || !Security.OneTimeToken.IsAddress(user))
        {
            return null;
        }

        var password = (Password ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        return new SmtpSettings(host, Port, user!, password, string.IsNullOrWhiteSpace(FromName) ? "Life Dashboard" : FromName.Trim());
    }
}

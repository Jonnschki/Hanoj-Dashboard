namespace LifeDashboard.Web.Mail;

/// <summary>Bot-Postfach (aus <see cref="MailOptions"/>), über das der Bot verschickt.</summary>
/// <param name="Host">SMTP-Server, z. B. smtp.gmail.com.</param>
/// <param name="Port">587 (STARTTLS) oder 465 (TLS).</param>
/// <param name="UserName">Anmeldename = Absenderadresse.</param>
/// <param name="Password">Passwort bzw. App-Passwort.</param>
/// <param name="FromName">Angezeigter Absendername.</param>
public sealed record SmtpSettings(string Host, int Port, string UserName, string Password, string FromName);

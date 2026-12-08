namespace LifeDashboard.Web;

/// <summary>Einstellungen der Web-App (Abschnitt "Web", per Umgebungsvariable z. B. <c>Web__PublicBaseUrl</c>).</summary>
public sealed class WebOptions
{
    public const string Section = "Web";

    /// <summary>
    /// Feste Adresse für die Konto-Logins (OAuth-Rückleitung), z. B. https://dashboard.tailnet-name.ts.net.
    /// Google akzeptiert weder IP-Adressen noch ".local". Leer = die gerade aufgerufene Adresse (nur lokal sinnvoll).
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>Datenordner (Konten, Daten je Benutzer, Schlüssel). Im Container /data.</summary>
    public string? DataDirectory { get; set; }
}

/// <summary>Login der Web-App (Abschnitt "Auth").</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>
    /// E-Mail-Adresse des Admin-Kontos (ADMIN_EMAIL). Beim ersten Start wird damit das Admin-Konto angelegt
    /// und die Daten aus der Zeit vor den Benutzerkonten übernommen.
    /// </summary>
    public string? AdminEmail { get; set; }

    /// <summary>Passwort-Hash für das Admin-Konto beim ersten Anlegen (erzeugen mit <c>--hash-password</c>, siehe README).</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Wie lange eine Anmeldung gültig bleibt (verlängert sich bei Nutzung).</summary>
    public int SessionDays { get; set; } = 30;
}

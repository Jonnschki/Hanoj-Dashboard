namespace LifeDashboard.Web;

/// <summary>Einstellungen der Web-App (Abschnitt "Web", per Umgebungsvariable z. B. <c>Web__PublicBaseUrl</c>).</summary>
public sealed class WebOptions
{
    public const string Section = "Web";

    /// <summary>
    /// Feste Adresse für die Konto-Logins (OAuth-Rückleitung), z. B. https://server.tailnet-name.ts.net:8443.
    /// Google akzeptiert weder IP-Adressen noch ".local". Leer = die gerade aufgerufene Adresse (nur lokal sinnvoll).
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>Datenordner (SQLite, verschlüsselte Tokens, Schlüssel). Im Container /data.</summary>
    public string? DataDirectory { get; set; }
}

/// <summary>Login der Web-App (ein Benutzer, Abschnitt "Auth").</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>Passwort-Hash (erzeugen mit <c>--hash-password</c>, siehe README). Leer = Login nicht möglich.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Wie lange eine Anmeldung gültig bleibt (verlängert sich bei Nutzung).</summary>
    public int SessionDays { get; set; } = 30;
}

using LifeDashboard.Web.Security;

namespace LifeDashboard.Web.Users;

/// <summary>
/// Beim Start: Admin-Konto aus der .env anlegen (ADMIN_EMAIL + DASHBOARD_PASSWORD_HASH; ein später geänderter Hash gilt
/// ebenfalls, siehe deploy/set-password.sh) und die Daten aus der Zeit
/// vor den Benutzerkonten (lifedashboard.db3, secrets.dat direkt im Datenordner) in dessen Ordner verschieben.
/// Ohne ADMIN_EMAIL bleiben alte Daten unangetastet liegen; kein neues Konto bekommt sie.
/// </summary>
public static class AccountBootstrap
{
    /// <summary>Dateien des bisherigen Einzelbenutzer-Betriebs (SQLite inkl. WAL, verschlüsselte Tokens).</summary>
    private static readonly string[] LegacyFiles = ["lifedashboard.db3", "lifedashboard.db3-wal", "lifedashboard.db3-shm", "secrets.dat"];

    public static void Run(AccountStore accounts, DataLocation data, AuthOptions auth, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(auth);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        var legacy = LegacyFiles.Any(f => File.Exists(Path.Combine(data.Directory, f)));
        var email = Account.Normalize(auth.AdminEmail);
        if (!OneTimeToken.IsAddress(email))
        {
            if (!string.IsNullOrWhiteSpace(auth.AdminEmail))
            {
                logger.LogWarning("ADMIN_EMAIL ist keine gültige E-Mail-Adresse. Admin-Konto wird nicht angelegt.");
            }

            if (legacy)
            {
                logger.LogWarning("Alte Daten im Datenordner gefunden, aber kein ADMIN_EMAIL gesetzt. Sie bleiben liegen, bis ADMIN_EMAIL eingetragen ist.");
            }

            return;
        }

        var admin = accounts.FindByEmail(email);
        if (admin is null)
        {
            if (!PasswordHash.LooksValid(auth.PasswordHash))
            {
                logger.LogWarning("Kein gültiger Passwort-Hash (DASHBOARD_PASSWORD_HASH) für das Admin-Konto. Siehe README.");
                return;
            }

            admin = new Account(Guid.NewGuid().ToString("N"), email, auth.PasswordHash!, AccountRole.Admin, EmailConfirmed: true, time.GetUtcNow(), EnvPasswordHash: auth.PasswordHash);
            if (!accounts.TryAdd(admin))
            {
                return;
            }

            logger.LogInformation("Admin-Konto angelegt");
        }
        else if (PasswordHash.LooksValid(auth.PasswordHash) && auth.PasswordHash != admin.EnvPasswordHash)
        {
            // Neuer Hash in der .env (deploy/set-password.sh): gilt ab jetzt, alte Anmeldungen enden. Notweg, falls
            // "Passwort vergessen" nicht geht (z. B. Bot-Postfach noch nicht eingerichtet).
            admin = accounts.Update(admin.Id, a => a with { PasswordHash = auth.PasswordHash!, EnvPasswordHash = auth.PasswordHash, SessionVersion = a.SessionVersion + 1 }) ?? admin;
            logger.LogInformation("Admin-Passwort aus der .env übernommen");
        }

        if (!legacy)
        {
            return;
        }

        var target = data.UserDirectory(admin.Id);
        if (File.Exists(Path.Combine(target, "lifedashboard.db3")) || File.Exists(Path.Combine(target, "secrets.dat")))
        {
            logger.LogWarning("Alte Daten im Datenordner, aber das Admin-Konto hat schon eigene. Nichts verschoben.");
            return;
        }

        Directory.CreateDirectory(target);
        foreach (var file in LegacyFiles.Where(f => File.Exists(Path.Combine(data.Directory, f))))
        {
            File.Move(Path.Combine(data.Directory, file), Path.Combine(target, file));
        }

        logger.LogInformation("Bisherige Daten ins Admin-Konto übernommen");
    }
}

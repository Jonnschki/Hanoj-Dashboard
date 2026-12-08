using LifeDashboard.Core.Common;

namespace LifeDashboard.Web.Users;

/// <summary>
/// Benutzerverwaltung für Admins: Konten sperren, entsperren und löschen.
/// Jede Aktion prüft selbst, dass ein Admin sie auslöst, und niemand kann sich selbst aussperren.
/// </summary>
public sealed class AccountAdminService(AccountStore accounts, UserDirectory users, DataLocation data, ILogger<AccountAdminService> logger)
{
    public IReadOnlyList<Account> All => [.. accounts.All.OrderByDescending(a => a.Role).ThenBy(a => a.Email, StringComparer.Ordinal)];

    /// <summary>Sperrt oder entsperrt ein Konto. Sperren meldet es sofort überall ab und stoppt Digest und Strava.</summary>
    public async Task<Result> SetBlockedAsync(Account? admin, string? id, bool blocked)
    {
        if (Check(admin, id) is { } problem)
        {
            return problem;
        }

        var updated = accounts.Update(id!, a => a with { Blocked = blocked, SessionVersion = blocked ? a.SessionVersion + 1 : a.SessionVersion });
        if (updated is null)
        {
            return Failure("Das Konto gibt es nicht mehr.");
        }

        if (blocked)
        {
            await users.CloseAsync(id!).ConfigureAwait(false);
        }

        logger.LogInformation("Konto {Action} durch Admin", blocked ? "gesperrt" : "entsperrt");
        return Result.Success();
    }

    /// <summary>Löscht ein Konto mit allen seinen Daten (Datenbank, Tokens). Nicht rückgängig zu machen.</summary>
    public async Task<Result> DeleteAsync(Account? admin, string? id)
    {
        if (Check(admin, id) is { } problem)
        {
            return problem;
        }

        if (!accounts.Remove(id!))
        {
            return Failure("Das Konto gibt es nicht mehr.");
        }

        await users.CloseAsync(id!).ConfigureAwait(false);
        var directory = data.UserDirectory(id!);
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Konto ist weg (kein Login, keine Dienste mehr); der Ordner bleibt nur als Datei-Rest liegen.
            logger.LogWarning("Daten eines gelöschten Kontos konnten nicht entfernt werden: {Type}", ex.GetType().Name);
            return Result.Success();
        }

        logger.LogInformation("Konto mit allen Daten gelöscht durch Admin");
        return Result.Success();
    }

    private Result? Check(Account? admin, string? id)
    {
        // Aktuellen Stand prüfen, nicht das in der Verbindung zwischengespeicherte Konto (könnte inzwischen gesperrt sein).
        if (admin is null || accounts.Find(admin.Id) is not { Role: AccountRole.Admin, IsActive: true })
        {
            return Failure("Nur Admins dürfen Konten verwalten.");
        }

        if (string.IsNullOrEmpty(id) || accounts.Find(id) is not { } target)
        {
            return Failure("Das Konto gibt es nicht mehr.");
        }

        if (target.Id == admin.Id)
        {
            return Failure("Das eigene Konto lässt sich hier nicht sperren oder löschen.");
        }

        return null;
    }

    private static Result Failure(string message) => Result.Failure(new Error("admin", message));
}

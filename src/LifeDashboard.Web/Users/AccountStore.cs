using System.Text.Json;
using System.Text.Json.Serialization;

namespace LifeDashboard.Web.Users;

/// <summary>Rolle eines Kontos. Admins verwalten die Benutzer (/admin/benutzer).</summary>
public enum AccountRole
{
    User,
    Admin,
}

/// <summary>
/// Ein Benutzerkonto. Von Links aus Mails (Bestätigung, Passwort) wird nur der Hash gespeichert.
/// <see cref="SessionVersion"/> steigt bei Passwortwechsel: alte Anmeldungen (Cookies) werden ungültig.
/// <see cref="EnvPasswordHash"/>: zuletzt übernommener Hash aus der .env (nur Admin, siehe <see cref="AccountBootstrap"/>).
/// </summary>
public sealed record Account(
    string Id,
    string Email,
    string PasswordHash,
    AccountRole Role,
    bool EmailConfirmed,
    DateTimeOffset CreatedUtc,
    int SessionVersion = 1,
    bool Blocked = false,
    string? ConfirmTokenHash = null,
    DateTimeOffset? ConfirmExpiresUtc = null,
    string? ResetTokenHash = null,
    DateTimeOffset? ResetExpiresUtc = null,
    string? EnvPasswordHash = null)
{
    /// <summary>Darf sich anmelden und bekommt Hintergrunddienste (Digest, Strava).</summary>
    [JsonIgnore]
    public bool IsActive => EmailConfirmed && !Blocked;

    /// <summary>Kleingeschrieben und ohne Leerzeichen: so wird gesucht und gespeichert.</summary>
    public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
}

/// <summary>
/// Alle Konten in einer Datei im Datenordner (accounts.json). Wenige Benutzer → komplett im Speicher,
/// jede Änderung wird atomar geschrieben (erst Temp-Datei, dann umbenennen).
/// </summary>
public sealed class AccountStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly Lock _lock = new();
    private List<Account> _accounts;

    public AccountStore(string path)
    {
        _path = path;
        _accounts = File.Exists(path)
            ? JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(path), Json) ?? []
            : [];
    }

    public IReadOnlyList<Account> All
    {
        get
        {
            lock (_lock)
            {
                return [.. _accounts];
            }
        }
    }

    public Account? Find(string? id)
    {
        lock (_lock)
        {
            return _accounts.Find(a => a.Id == id);
        }
    }

    public Account? FindByEmail(string? email)
    {
        var normalized = Account.Normalize(email);
        lock (_lock)
        {
            return _accounts.Find(a => a.Email == normalized);
        }
    }

    /// <summary>Legt ein Konto an. False, wenn die Adresse schon vergeben ist.</summary>
    public bool TryAdd(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (_lock)
        {
            if (_accounts.Exists(a => a.Email == account.Email || a.Id == account.Id))
            {
                return false;
            }

            Save([.. _accounts, account]);
            return true;
        }
    }

    /// <summary>Entfernt ein Konto. False, wenn es nicht (mehr) existiert.</summary>
    public bool Remove(string id)
    {
        lock (_lock)
        {
            var index = _accounts.FindIndex(a => a.Id == id);
            if (index < 0)
            {
                return false;
            }

            var copy = new List<Account>(_accounts);
            copy.RemoveAt(index);
            Save(copy);
            return true;
        }
    }

    /// <summary>Ändert ein Konto (per <c>with</c>). Liefert das neue Konto oder null, wenn es nicht (mehr) existiert.</summary>
    public Account? Update(string id, Func<Account, Account> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_lock)
        {
            var index = _accounts.FindIndex(a => a.Id == id);
            if (index < 0)
            {
                return null;
            }

            var updated = change(_accounts[index]) with { Id = id, Email = _accounts[index].Email };
            var copy = new List<Account>(_accounts) { [index] = updated };
            Save(copy);
            return updated;
        }
    }

    private void Save(List<Account> accounts)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(accounts, Json));
        File.Move(temp, _path, overwrite: true);
        _accounts = accounts;
    }
}

namespace LifeDashboard.Web.Security;

/// <summary>
/// Bremse gegen Passwort-Raten: Nach <see cref="MaxFailures"/> Fehlversuchen ist der Login für eine Adresse
/// <see cref="LockDuration"/> lang gesperrt. Gezählt wird je E-Mail-Adresse (auch für unbekannte Adressen,
/// damit man an der Sperre nicht erkennt, ob es ein Konto gibt). Fremde können so nur einzelne Adressen
/// kurz sperren, nicht den Login für alle.
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    /// <summary>Ab so vielen Einträgen werden abgelaufene aufgeräumt (Speicher bleibt klein).</summary>
    private const int CleanupThreshold = 1000;

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset? LockedUntil;
        public DateTimeOffset LastFailure;
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>True, solange die Adresse gesperrt ist; <paramref name="remaining"/> = Restzeit.</summary>
    public bool IsLocked(string key, out TimeSpan remaining)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_entries.TryGetValue(Key(key), out var entry))
            {
                if (entry.LockedUntil is { } until && until > now)
                {
                    remaining = until - now;
                    return true;
                }

                if (entry.LockedUntil is not null)
                {
                    _entries.Remove(Key(key));
                }
            }

            remaining = TimeSpan.Zero;
            return false;
        }
    }

    /// <summary>Zählt einen Fehlversuch; ab dem fünften wird die Adresse gesperrt.</summary>
    public void RegisterFailure(string key)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_entries.Count >= CleanupThreshold)
            {
                foreach (var stale in _entries.Where(e => e.Value.LastFailure + LockDuration < now && (e.Value.LockedUntil is null || e.Value.LockedUntil < now)).Select(e => e.Key).ToList())
                {
                    _entries.Remove(stale);
                }
            }

            if (!_entries.TryGetValue(Key(key), out var entry))
            {
                entry = new Entry();
                _entries[Key(key)] = entry;
            }

            entry.Failures++;
            entry.LastFailure = now;
            if (entry.Failures >= MaxFailures)
            {
                entry.LockedUntil = now + LockDuration;
            }
        }
    }

    /// <summary>Nach erfolgreichem Login zurücksetzen.</summary>
    public void Reset(string key)
    {
        lock (_lock)
        {
            _entries.Remove(Key(key));
        }
    }

    private static string Key(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant();
}

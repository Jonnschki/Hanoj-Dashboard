namespace LifeDashboard.Web.Security;

/// <summary>
/// Bremse gegen Passwort-Raten: Nach <see cref="MaxFailures"/> Fehlversuchen ist der Login für <see cref="LockDuration"/>
/// gesperrt. Es gibt nur einen Benutzer, deshalb gilt die Sperre global (unabhängig von der IP-Adresse).
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly Lock _lock = new();
    private int _failures;
    private DateTimeOffset? _lockedUntil;

    /// <summary>True, solange gesperrt ist; <paramref name="remaining"/> = Restzeit.</summary>
    public bool IsLocked(out TimeSpan remaining)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_lockedUntil is { } until && until > now)
            {
                remaining = until - now;
                return true;
            }

            if (_lockedUntil is not null)
            {
                _lockedUntil = null;
                _failures = 0;
            }

            remaining = TimeSpan.Zero;
            return false;
        }
    }

    /// <summary>Zählt einen Fehlversuch; ab dem fünften wird gesperrt.</summary>
    public void RegisterFailure()
    {
        lock (_lock)
        {
            _failures++;
            if (_failures >= MaxFailures)
            {
                _lockedUntil = time.GetUtcNow() + LockDuration;
            }
        }
    }

    /// <summary>Nach erfolgreichem Login zurücksetzen.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _failures = 0;
            _lockedUntil = null;
        }
    }
}

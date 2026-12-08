using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Auth;
using LifeDashboard.Infrastructure.Strava;

namespace LifeDashboard.Web.Accounts;

/// <summary>Stand der Strava-Anbindung.</summary>
public enum SportStatus
{
    /// <summary>Demo-Modus: Beispieldaten, Sport immer sichtbar.</summary>
    Demo,

    /// <summary>Keine Client-ID/Secret (weder Einstellungen noch Konfiguration).</summary>
    NotConfigured,

    /// <summary>Zugangsdaten da, Konto aber nicht verbunden.</summary>
    NotConnected,

    /// <summary>Strava verbunden.</summary>
    Connected,
}

/// <summary>
/// Sport (Seite, Dashboard-Kachel, Menü, Export, Sport-Einstellungen) ist gesperrt, bis Strava angebunden ist.
/// Einzige Stelle, die das entscheidet.
/// </summary>
public sealed class SportAccess(Func<Task<SportStatus>> status)
{
    /// <summary>Status aus den registrierten Diensten: ohne Strava-Abgleich (Demo-Modus) immer frei.</summary>
    public static SportAccess FromServices(IServiceProvider services) => new(() =>
        services.GetService<StravaActivitySync>() is null
            ? Task.FromResult(SportStatus.Demo)
            : EvaluateAsync(services.GetRequiredKeyedService<OAuthSession>(ProviderKind.Strava)));

    public Task<SportStatus> GetStatusAsync() => status();

    public async Task<bool> IsUnlockedAsync() => IsUnlocked(await GetStatusAsync());

    /// <summary>Status einer Strava-Sitzung: erst Zugangsdaten, dann Verbindung.</summary>
    public static async Task<SportStatus> EvaluateAsync(OAuthSession session)
    {
        if (!session.IsConfigured)
        {
            return SportStatus.NotConfigured;
        }

        return await session.IsConnectedAsync() ? SportStatus.Connected : SportStatus.NotConnected;
    }

    public static bool IsUnlocked(SportStatus status) => status is SportStatus.Demo or SportStatus.Connected;

    /// <summary>Hinweis, was für die Freischaltung noch fehlt.</summary>
    public static string LockedMessage(SportStatus status) => status switch
    {
        SportStatus.NotConfigured => "Sport ist gesperrt: Zuerst unter Einstellungen → Strava & Sport Client-ID und Client-Secret der eigenen Strava-API-App speichern.",
        SportStatus.NotConnected => "Sport ist gesperrt: Unter Einstellungen → Konten Strava verbinden.",
        _ => string.Empty,
    };
}

using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Users;

namespace LifeDashboard.Web.Accounts;

/// <summary>
/// Strava im Hintergrund, für jedes aktive Konto: übernimmt die Zugangsdaten aus dessen Einstellungen
/// und gleicht alle 30 Minuten die Aktivitäten ab (inkl. Hevy-Sätzen neuer Krafttrainings).
/// </summary>
public sealed class StravaSyncService(UserDirectory users, ILogger<StravaSyncService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            foreach (var (_, services) in users.Active())
            {
                await SyncAsync(services, stoppingToken);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SyncAsync(IServiceProvider services, CancellationToken stoppingToken)
    {
        if (services.GetService<StravaActivitySync>() is not { } sync)
        {
            return; // Demo-Modus
        }

        try
        {
            var result = await sync.SyncAsync(stoppingToken);
            if (result.IsSuccess && result.Value.Activities > 0)
            {
                logger.LogInformation("Strava abgeglichen: {Count} Aktivitäten, {Details} Details, {Pending} offen", result.Value.Activities, result.Value.DetailsLoaded, result.Value.DetailsPending);
            }
            else if (result.IsFailure)
            {
                logger.LogInformation("Strava-Abgleich fehlgeschlagen: {Error}", result.Error.Code);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TaskCanceledException && !stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Strava-Abgleich fehlgeschlagen: {Type}", ex.GetType().Name);
        }
    }
}

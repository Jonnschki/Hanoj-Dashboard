using LifeDashboard.Infrastructure.Strava;

namespace LifeDashboard.Web.Accounts;

/// <summary>
/// Strava im Hintergrund: übernimmt beim Start die Zugangsdaten aus den Einstellungen
/// und gleicht danach alle 30 Minuten die Aktivitäten ab (inkl. Hevy-Sätzen neuer Krafttrainings).
/// </summary>
public sealed class StravaSyncService(IServiceProvider services, ILogger<StravaSyncService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Vor dem ersten Request: sonst würde "Strava verbinden" noch die Client-ID aus der Konfiguration verwenden.
        await services.GetRequiredService<StravaCredentialStore>().ApplyAsync();
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (services.GetService<StravaActivitySync>() is not { } sync)
        {
            return; // Demo-Modus
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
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
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

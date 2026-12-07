using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace LifeDashboard.Infrastructure.Strava;

/// <summary>Ergebnis eines Abgleichs mit Strava.</summary>
public sealed record StravaSyncResult(int Activities, int DetailsLoaded, int DetailsPending);

/// <summary>
/// Holt Aktivitäten aus Strava in den lokalen Speicher:
/// - Liste ab der neuesten gespeicherten Aktivität (minus <see cref="Overlap"/> für nachträgliche Änderungen),
///   beim ersten Mal <see cref="InitialHistory"/> zurück,
/// - danach Details (Beschreibung mit Hevy-Sätzen) für neue Krafttrainings, höchstens <see cref="MaxDetailsPerRun"/> pro Lauf
///   (Strava erlaubt 100 Anfragen je 15 Minuten; der Rest kommt beim nächsten Lauf).
/// </summary>
public sealed class StravaActivitySync(StravaActivityProvider strava, Func<Task<bool>> isConnected, SqliteActivityStore store, IClock clock, ILogger<StravaActivitySync> logger)
{
    public static readonly TimeSpan InitialHistory = TimeSpan.FromDays(365);
    public static readonly TimeSpan Overlap = TimeSpan.FromDays(7);
    public const int MaxDetailsPerRun = 40;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Result<StravaSyncResult>> SyncAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!await isConnected().ConfigureAwait(false))
            {
                return Result.Success(new StravaSyncResult(0, 0, 0)); // nicht verbunden: nichts abgleichen, gespeicherte Daten bleiben
            }

            var newest = await store.GetNewestStartAsync().ConfigureAwait(false);
            var windowStart = newest is { } n ? n - Overlap : clock.UtcNow - InitialHistory;
            var list = await strava.GetActivitiesAsync(windowStart, ct).ConfigureAwait(false);
            if (list.IsFailure)
            {
                return Result.Failure<StravaSyncResult>(list.Error);
            }

            await store.ReplaceWindowAsync(ProviderKind.Strava, windowStart, list.Value).ConfigureAwait(false);

            var loaded = 0;
            var missing = await store.GetMissingDetailsAsync(NeedsDetails, MaxDetailsPerRun).ConfigureAwait(false);
            foreach (var activity in missing)
            {
                var detail = await strava.GetActivityAsync(activity.Id, ct).ConfigureAwait(false);
                if (detail.IsFailure)
                {
                    logger.LogInformation("Strava-Details nicht geladen: {Error}", detail.Error.Code);
                    break; // z. B. Rate-Limit: beim nächsten Lauf weiter
                }

                await store.SaveDetailsAsync(detail.Value).ConfigureAwait(false);
                loaded++;
            }

            var pending = (await store.GetMissingDetailsAsync(NeedsDetails, int.MaxValue).ConfigureAwait(false)).Count;
            await store.SetLastSyncAsync(clock.UtcNow).ConfigureAwait(false);
            return Result.Success(new StravaSyncResult(list.Value.Count, loaded, pending));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Details braucht nur Krafttraining (Hevy-Sätze in der Beschreibung).</summary>
    public static bool NeedsDetails(SportActivity activity) => activity.IsStrength;
}

/// <summary>
/// <see cref="IActivityProvider"/> aus dem lokalen Speicher. Ist der letzte Abgleich älter als <see cref="MaxAge"/>,
/// wird vorher abgeglichen (App: beim Öffnen der Seite; Web zusätzlich alle 30 Minuten im Hintergrund).
/// Schlägt der Abgleich fehl, gibt es die gespeicherten Daten; ohne gespeicherte Daten den Fehler.
/// </summary>
public sealed class CachedActivityProvider(StravaActivitySync sync, SqliteActivityStore store, IClock clock, ILogger<CachedActivityProvider> logger) : IActivityProvider
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    public ProviderKind Kind => ProviderKind.Strava;

    public async Task<Result<IReadOnlyList<SportActivity>>> GetActivitiesAsync(DateTimeOffset afterUtc, CancellationToken cancellationToken = default)
    {
        var last = await store.GetLastSyncAsync().ConfigureAwait(false);
        if (last is null || clock.UtcNow - last > MaxAge)
        {
            var result = await sync.SyncAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                if (result.Error.Code == "auth.not_connected" || (await store.CountAsync().ConfigureAwait(false)) == 0)
                {
                    return Result.Failure<IReadOnlyList<SportActivity>>(result.Error);
                }

                logger.LogInformation("Strava-Abgleich fehlgeschlagen, gespeicherte Daten: {Error}", result.Error.Code);
            }
        }

        return Result.Success(await store.GetSinceAsync(afterUtc).ConfigureAwait(false));
    }
}

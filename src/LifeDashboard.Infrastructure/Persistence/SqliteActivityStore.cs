using System.Text.Json;
using System.Text.Json.Serialization;
using LifeDashboard.Core.Domain;
using SQLite;

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>
/// Lokaler Speicher der Sportaktivitäten (Tabelle "Activity"). Die Aktivität liegt als JSON vor,
/// damit neue Felder keine Migration brauchen. Zeitpunkt des letzten Abgleichs in "Setting".
/// </summary>
public sealed class SqliteActivityStore(SqliteDatabase database)
{
    private const string LastSyncKey = "activities.lastSyncUtc";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Aktivitäten ab <paramref name="afterUtc"/>, neueste zuerst.</summary>
    public async Task<IReadOnlyList<SportActivity>> GetSinceAsync(DateTimeOffset afterUtc)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<ActivityRow>(
            "SELECT * FROM Activity WHERE StartUtcTicks >= ? ORDER BY StartUtcTicks DESC", afterUtc.UtcTicks).ConfigureAwait(false);
        return rows.Select(ToDomain).OfType<SportActivity>().ToList();
    }

    /// <summary>Start der neuesten gespeicherten Aktivität (null = noch nichts gespeichert).</summary>
    public async Task<DateTimeOffset?> GetNewestStartAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var ticks = await db.ExecuteScalarAsync<long?>("SELECT MAX(StartUtcTicks) FROM Activity").ConfigureAwait(false);
        return ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;
    }

    public async Task<int> CountAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Activity").ConfigureAwait(false);
    }

    /// <summary>
    /// Übernimmt die Liste aus Strava für den Zeitraum ab <paramref name="windowStartUtc"/>:
    /// neue und geänderte Aktivitäten speichern (Beschreibung bleibt erhalten, die Liste liefert keine),
    /// in Strava gelöschte Aktivitäten im Zeitraum entfernen.
    /// </summary>
    public async Task ReplaceWindowAsync(ProviderKind provider, DateTimeOffset windowStartUtc, IReadOnlyList<SportActivity> activities)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var existing = (await db.QueryAsync<ActivityRow>(
                "SELECT * FROM Activity WHERE Provider = ? AND StartUtcTicks >= ?", provider.ToString(), windowStartUtc.UtcTicks).ConfigureAwait(false))
            .ToDictionary(r => r.Id, StringComparer.Ordinal);

        await db.RunInTransactionAsync(tx =>
        {
            foreach (var activity in activities)
            {
                var keep = existing.TryGetValue(activity.Id, out var row) && row.DetailsLoaded == 1 ? ToDomain(row) : null;
                var merged = keep is null ? activity : activity with
                {
                    Description = keep.Description,
                    AverageHeartRate = activity.AverageHeartRate ?? keep.AverageHeartRate,
                    ElevationGainMeters = activity.ElevationGainMeters ?? keep.ElevationGainMeters,
                };

                // Nach einer Änderung in Strava (z. B. Titel oder Sportart) die Details neu holen.
                var detailsLoaded = keep is not null && keep.Name == activity.Name && keep.SportType == activity.SportType ? 1 : 0;
                Upsert(tx, merged, detailsLoaded);
            }

            var current = activities.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var gone in existing.Keys.Where(id => !current.Contains(id)))
            {
                tx.Execute("DELETE FROM Activity WHERE Provider = ? AND Id = ?", provider.ToString(), gone);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Speichert die Details (Beschreibung) einer Aktivität.</summary>
    public async Task SaveDetailsAsync(SportActivity activity)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.RunInTransactionAsync(tx => Upsert(tx, activity, 1)).ConfigureAwait(false);
    }

    /// <summary>Aktivitäten, deren Details noch fehlen (neueste zuerst), z. B. Krafttrainings ohne Hevy-Sätze.</summary>
    public async Task<IReadOnlyList<SportActivity>> GetMissingDetailsAsync(Func<SportActivity, bool> needsDetails, int max)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<ActivityRow>("SELECT * FROM Activity WHERE DetailsLoaded = 0 ORDER BY StartUtcTicks DESC").ConfigureAwait(false);
        return rows.Select(ToDomain).OfType<SportActivity>().Where(needsDetails).Take(max).ToList();
    }

    /// <summary>Markiert eine Aktivität als „Details nicht nötig/nicht abrufbar“, damit sie nicht jedes Mal erneut abgefragt wird.</summary>
    public async Task MarkDetailsLoadedAsync(ProviderKind provider, string id)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync("UPDATE Activity SET DetailsLoaded = 1 WHERE Provider = ? AND Id = ?", provider.ToString(), id).ConfigureAwait(false);
    }

    public async Task<DateTimeOffset?> GetLastSyncAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var value = await db.ExecuteScalarAsync<string?>("SELECT Value FROM Setting WHERE Key = ?", LastSyncKey).ConfigureAwait(false);
        return long.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var ticks) ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
    }

    public async Task SetLastSyncAsync(DateTimeOffset utc)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync("INSERT OR REPLACE INTO Setting (Key, Value) VALUES (?, ?)", LastSyncKey, utc.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
    }

    /// <summary>Alle gespeicherten Aktivitäten löschen (z. B. nach dem Trennen des Kontos).</summary>
    public async Task ClearAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync("DELETE FROM Activity").ConfigureAwait(false);
        await db.ExecuteAsync("DELETE FROM Setting WHERE Key = ?", LastSyncKey).ConfigureAwait(false);
    }

    private static void Upsert(SQLiteConnection tx, SportActivity a, int detailsLoaded)
        => tx.Execute(
            "INSERT OR REPLACE INTO Activity (Id, Provider, StartUtcTicks, SportType, DetailsLoaded, Json) VALUES (?, ?, ?, ?, ?, ?)",
            a.Id, a.Provider.ToString(), a.StartUtc.UtcTicks, a.SportType, detailsLoaded, JsonSerializer.Serialize(a, Json));

    private static SportActivity? ToDomain(ActivityRow row)
    {
        try
        {
            return JsonSerializer.Deserialize<SportActivity>(row.Json, Json);
        }
        catch (JsonException)
        {
            return null; // beschädigte Zeile: wird beim nächsten Abgleich neu geschrieben
        }
    }

    [Preserve(AllMembers = true)]
    internal sealed class ActivityRow
    {
        public string Id { get; set; } = string.Empty;

        public string Provider { get; set; } = string.Empty;

        public long StartUtcTicks { get; set; }

        public string SportType { get; set; } = string.Empty;

        public int DetailsLoaded { get; set; }

        public string Json { get; set; } = string.Empty;
    }
}

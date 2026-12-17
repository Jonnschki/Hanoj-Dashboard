using System.Globalization;
using LifeDashboard.Core.Habits;
using LifeDashboard.Infrastructure.Demo;
using SQLite;

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>
/// Gewohnheiten und ihre Häkchen (Tabellen "Habit" und "HabitCheck", nur in der Datenbank des Benutzers).
/// Im Demo-Modus (<paramref name="demo"/> gesetzt) kommen beim ersten Zugriff auf eine leere Tabelle Beispiele dazu.
/// </summary>
public sealed class SqliteHabitStore(SqliteDatabase database, HabitDemoSeed? demo = null)
{
    private const string DateFormat = "yyyy-MM-dd";

    private readonly Lock _gate = new();
    private Task? _seed;

    /// <summary>Alle Gewohnheiten (auch archivierte), in der eingestellten Reihenfolge.</summary>
    public async Task<IReadOnlyList<Habit>> GetHabitsAsync()
    {
        var db = await ConnectAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<HabitRow>("SELECT * FROM Habit ORDER BY SortOrder, CreatedUtcTicks").ConfigureAwait(false);
        return [.. rows.Select(ToDomain)];
    }

    public async Task<Habit?> FindAsync(string id)
    {
        var db = await ConnectAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<HabitRow>("SELECT * FROM Habit WHERE Id = ?", id).ConfigureAwait(false);
        return rows.Count == 0 ? null : ToDomain(rows[0]);
    }

    /// <summary>Speichert neu oder überschreibt (auch Reihenfolge und Archiv-Stand).</summary>
    public async Task SaveAsync(Habit habit)
    {
        ArgumentNullException.ThrowIfNull(habit);
        var db = await ConnectAsync().ConfigureAwait(false);
        await db.ExecuteAsync(
            "INSERT OR REPLACE INTO Habit (Id, Name, Emoji, Frequency, TimesPerWeek, SortOrder, CreatedUtcTicks, ArchivedUtcTicks) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            habit.Id,
            habit.Name,
            habit.Emoji,
            habit.Frequency.ToString(),
            habit.TimesPerWeek,
            habit.SortOrder,
            habit.CreatedUtc.UtcTicks,
            habit.ArchivedUtc?.UtcTicks).ConfigureAwait(false);
    }

    /// <summary>Löscht die Gewohnheit samt Verlauf. Liefert false, wenn es sie nicht gibt.</summary>
    public async Task<bool> DeleteAsync(string id)
    {
        var db = await ConnectAsync().ConfigureAwait(false);
        var deleted = 0;
        await db.RunInTransactionAsync(tx =>
        {
            tx.Execute("DELETE FROM HabitCheck WHERE HabitId = ?", id);
            deleted = tx.Execute("DELETE FROM Habit WHERE Id = ?", id);
        }).ConfigureAwait(false);
        return deleted > 0;
    }

    /// <summary>Häkchen ab einem Tag (inklusive), alle Gewohnheiten.</summary>
    public async Task<IReadOnlyList<HabitCheck>> GetChecksAsync(DateOnly from)
    {
        var db = await ConnectAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<CheckRow>("SELECT * FROM HabitCheck WHERE Date >= ?", Text(from)).ConfigureAwait(false);
        return [.. rows.Select(r => new HabitCheck(r.HabitId, DateOnly.ParseExact(r.Date, DateFormat, CultureInfo.InvariantCulture)))];
    }

    /// <summary>Hakt einen Tag ab bzw. nimmt das Häkchen zurück (mehrfaches Abhaken bleibt ein Häkchen).</summary>
    public async Task SetCheckedAsync(string habitId, DateOnly date, bool done)
    {
        var db = await ConnectAsync().ConfigureAwait(false);
        await db.ExecuteAsync(
            done ? "INSERT OR IGNORE INTO HabitCheck (HabitId, Date) VALUES (?, ?)" : "DELETE FROM HabitCheck WHERE HabitId = ? AND Date = ?",
            habitId,
            Text(date)).ConfigureAwait(false);
    }

    private static string Text(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private async Task<SQLiteAsyncConnection> ConnectAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        if (demo is not null)
        {
            lock (_gate)
            {
                _seed ??= SeedDemoAsync(db, demo);
            }

            await _seed.ConfigureAwait(false);
        }

        return db;
    }

    /// <summary>Beispiel-Gewohnheiten, nur wenn noch keine da sind.</summary>
    private static async Task SeedDemoAsync(SQLiteAsyncConnection db, HabitDemoSeed demo)
    {
        if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Habit").ConfigureAwait(false) > 0)
        {
            return;
        }

        var (habits, checks) = demo.Create();
        await db.RunInTransactionAsync(tx =>
        {
            foreach (var h in habits)
            {
                tx.Execute(
                    "INSERT INTO Habit (Id, Name, Emoji, Frequency, TimesPerWeek, SortOrder, CreatedUtcTicks, ArchivedUtcTicks) VALUES (?, ?, ?, ?, ?, ?, ?, NULL)",
                    h.Id, h.Name, h.Emoji, h.Frequency.ToString(), h.TimesPerWeek, h.SortOrder, h.CreatedUtc.UtcTicks);
            }

            foreach (var c in checks)
            {
                tx.Execute("INSERT OR IGNORE INTO HabitCheck (HabitId, Date) VALUES (?, ?)", c.HabitId, Text(c.Date));
            }
        }).ConfigureAwait(false);
    }

    private static Habit ToDomain(HabitRow row) => new(
        row.Id,
        row.Name,
        row.Emoji,
        Enum.TryParse<HabitFrequency>(row.Frequency, out var frequency) ? frequency : HabitFrequency.Daily,
        row.TimesPerWeek,
        row.SortOrder,
        new DateTimeOffset(row.CreatedUtcTicks, TimeSpan.Zero))
    {
        ArchivedUtc = row.ArchivedUtcTicks is { } archived ? new DateTimeOffset(archived, TimeSpan.Zero) : null,
    };

    [Preserve(AllMembers = true)]
    internal sealed class HabitRow
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string? Emoji { get; set; }

        public string Frequency { get; set; } = string.Empty;

        public int TimesPerWeek { get; set; }

        public int SortOrder { get; set; }

        public long CreatedUtcTicks { get; set; }

        public long? ArchivedUtcTicks { get; set; }
    }

    [Preserve(AllMembers = true)]
    internal sealed class CheckRow
    {
        public string HabitId { get; set; } = string.Empty;

        public string Date { get; set; } = string.Empty;
    }
}

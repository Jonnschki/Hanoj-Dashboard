using System.Globalization;
using LifeDashboard.Core.Todos;
using SQLite;

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>Aufgaben des Benutzers (Tabelle "Todo"). Erledigte Aufgaben werden nach 30 Tagen aufgeräumt.</summary>
public sealed class SqliteTodoStore(SqliteDatabase database)
{
    /// <summary>Erledigte Aufgaben bleiben so lange gespeichert (Wochenrückblick, „Rückgängig“).</summary>
    public static readonly TimeSpan KeepDoneFor = TimeSpan.FromDays(30);

    private const string DateFormat = "yyyy-MM-dd";
    private const string TimeFormat = "HH:mm";

    /// <summary>Offene Aufgaben und erledigte der letzten 30 Tage.</summary>
    public async Task<IReadOnlyList<TodoItem>> GetAllAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<TodoRow>("SELECT * FROM Todo").ConfigureAwait(false);
        return [.. rows.Select(ToDomain)];
    }

    public async Task<TodoItem?> FindAsync(string id)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<TodoRow>("SELECT * FROM Todo WHERE Id = ?", id).ConfigureAwait(false);
        return rows.Count == 0 ? null : ToDomain(rows[0]);
    }

    /// <summary>Speichert neu oder überschreibt.</summary>
    public async Task SaveAsync(TodoItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.RunInTransactionAsync(tx => Upsert(tx, item)).ConfigureAwait(false);
    }

    /// <summary>Speichert ein Abhaken: den erledigten Termin und bei Serien den nächsten, gemeinsam oder gar nicht.</summary>
    public async Task SaveAsync(TodoCompletion completion)
    {
        ArgumentNullException.ThrowIfNull(completion);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.RunInTransactionAsync(tx =>
        {
            Upsert(tx, completion.Done);
            if (completion.Next is { } next)
            {
                Upsert(tx, next);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Hakt ab bzw. öffnet wieder, ohne Wiederholung zu beachten (dafür <see cref="TodoItem.Complete"/>). Liefert false, wenn es die Aufgabe nicht gibt.</summary>
    public async Task<bool> SetDoneAsync(string id, bool done, DateTimeOffset nowUtc)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync("UPDATE Todo SET DoneUtcTicks = ? WHERE Id = ?", done ? nowUtc.UtcTicks : null, id).ConfigureAwait(false) > 0;
    }

    public async Task MarkRemindedAsync(string id)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync("UPDATE Todo SET ReminderSent = 1 WHERE Id = ?", id).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(string id)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync("DELETE FROM Todo WHERE Id = ?", id).ConfigureAwait(false) > 0;
    }

    private static void Upsert(SQLiteConnection tx, TodoItem item) => tx.Execute(
        "INSERT OR REPLACE INTO Todo (Id, Title, DueDate, DueTime, CreatedUtcTicks, DoneUtcTicks, ReminderSent, Repeat, RepeatAnchor, "
        + "ListName, Priority, Notes, PlanCalendarId, PlanEventId, PlanStartUtcTicks, PlanMinutes) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
        item.Id,
        item.Title,
        item.DueDate?.ToString(DateFormat, CultureInfo.InvariantCulture),
        item.DueTime?.ToString(TimeFormat, CultureInfo.InvariantCulture),
        item.CreatedUtc.UtcTicks,
        item.DoneUtc?.UtcTicks,
        item.ReminderSent ? 1 : 0,
        item.Repeat.ToString(),
        item.RepeatAnchor?.ToString(DateFormat, CultureInfo.InvariantCulture),
        item.ListName,
        item.Priority.ToString(),
        item.Notes,
        item.Plan?.CalendarId,
        item.Plan?.EventId,
        item.Plan?.StartUtc.UtcTicks,
        item.Plan?.Minutes);

    /// <summary>Entfernt Aufgaben, die vor mehr als <see cref="KeepDoneFor"/> erledigt wurden.</summary>
    public async Task<int> CleanUpAsync(DateTimeOffset nowUtc)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync("DELETE FROM Todo WHERE DoneUtcTicks IS NOT NULL AND DoneUtcTicks < ?", (nowUtc - KeepDoneFor).UtcTicks).ConfigureAwait(false);
    }

    private static TodoItem ToDomain(TodoRow row) => new(
        row.Id,
        row.Title,
        DateOnly.TryParseExact(row.DueDate, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
        TimeOnly.TryParseExact(row.DueTime, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null,
        new DateTimeOffset(row.CreatedUtcTicks, TimeSpan.Zero))
    {
        DoneUtc = row.DoneUtcTicks is { } done ? new DateTimeOffset(done, TimeSpan.Zero) : null,
        ReminderSent = row.ReminderSent != 0,
        Repeat = Enum.TryParse<TodoRepeat>(row.Repeat, out var repeat) && Enum.IsDefined(repeat) ? repeat : TodoRepeat.None,
        RepeatAnchor = DateOnly.TryParseExact(row.RepeatAnchor, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var anchor) ? anchor : null,
        ListName = row.ListName,
        Priority = Enum.TryParse<TodoPriority>(row.Priority, out var priority) && Enum.IsDefined(priority) ? priority : TodoPriority.Normal,
        Notes = row.Notes,
        Plan = row is { PlanCalendarId: { Length: > 0 } calendarId, PlanEventId: { Length: > 0 } eventId, PlanStartUtcTicks: { } start, PlanMinutes: > 0 and var minutes }
            ? new TodoPlan(calendarId, eventId, new DateTimeOffset(start, TimeSpan.Zero), minutes)
            : null,
    };

    [Preserve(AllMembers = true)]
    internal sealed class TodoRow
    {
        public string Id { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string? DueDate { get; set; }

        public string? DueTime { get; set; }

        public long CreatedUtcTicks { get; set; }

        public long? DoneUtcTicks { get; set; }

        public int ReminderSent { get; set; }

        public string? Repeat { get; set; }

        public string? RepeatAnchor { get; set; }

        public string? ListName { get; set; }

        public string? Priority { get; set; }

        public string? Notes { get; set; }

        public string? PlanCalendarId { get; set; }

        public string? PlanEventId { get; set; }

        public long? PlanStartUtcTicks { get; set; }

        public int? PlanMinutes { get; set; }
    }
}

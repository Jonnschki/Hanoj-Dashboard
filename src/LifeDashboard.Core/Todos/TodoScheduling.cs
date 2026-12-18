using LifeDashboard.Core.CalendarEditing;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.Todos;

/// <summary>
/// Aufgaben im Kalender einplanen: freie Zeiten finden und den Termin-Entwurf bauen. Geschrieben wird nur über
/// <see cref="OwnEventWriter"/> (also nur in eigene Kalender, über das Schreib-Tor).
/// </summary>
public static class TodoScheduling
{
    /// <summary>Auswahl für die Dauer in Minuten.</summary>
    public static IReadOnlyList<int> DurationChoices { get; } = [15, 30, 45, 60, 90, 120];

    public const int DefaultMinutes = 30;

    /// <summary>Hinweis in der Terminbeschreibung, damit man im Kalender sieht, woher der Termin kommt.</summary>
    public const string NoteFooter = "Aufgabe aus dem Life Dashboard";

    /// <summary>Freie Zeiten werden nur in diesem Tagesfenster gesucht.</summary>
    public static readonly TimeOnly DayStart = new(8, 0);

    public static readonly TimeOnly DayEnd = new(20, 0);

    private const int StepMinutes = 15;

    /// <summary>
    /// Die nächsten freien Zeitfenster für <paramref name="minutes"/> Minuten, frühestens ab jetzt (auf 15 Minuten
    /// aufgerundet), zwischen 8 und 20 Uhr, höchstens <paramref name="days"/> Tage voraus, je Tag höchstens zwei Vorschläge.
    /// Termine mit „Frei“ und ganztägige Termine blockieren nicht.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> FreeSlots(
        IEnumerable<CalendarEvent> events, DateTimeOffset nowUtc, TimeZoneInfo zone, int minutes, int days = 3, int max = 3)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        var busy = events
            .Where(e => e.ShowAs != ShowAs.Free)
            .Select(e => e.Schedule)
            .OfType<TimedSchedule>()
            .Select(s => (s.StartUtc, s.EndUtc))
            .OrderBy(b => b.StartUtc)
            .ToList();

        var result = new List<DateTimeOffset>();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).Date);
        for (var d = 0; d < days && result.Count < max; d++)
        {
            var day = today.AddDays(d);
            var perDay = 0;
            var candidate = ToUtc(day.ToDateTime(DayStart), zone);
            var dayEnd = ToUtc(day.ToDateTime(DayEnd), zone);
            if (candidate < nowUtc)
            {
                candidate = RoundUp(nowUtc);
            }

            while (candidate.AddMinutes(minutes) <= dayEnd && perDay < 2 && result.Count < max)
            {
                var end = candidate.AddMinutes(minutes);
                var blocking = busy.Where(b => b.StartUtc < end && b.EndUtc > candidate).Select(b => (DateTimeOffset?)b.EndUtc).Max();
                if (blocking is { } blockedUntil)
                {
                    candidate = RoundUp(blockedUntil);
                    continue;
                }

                result.Add(candidate);
                perDay++;

                // Zweiter Vorschlag des Tages nicht direkt anschließend, sondern nach dem nächsten Termin bzw. 2 Stunden später.
                candidate = RoundUp(Max(end, busy.Where(b => b.StartUtc >= end).Select(b => (DateTimeOffset?)b.EndUtc).FirstOrDefault() ?? end.AddHours(2)));
            }
        }

        return result;
    }

    /// <summary>Termin-Entwurf für eine Aufgabe (Titel, Notizen mit Herkunftshinweis, Zeit in Ortszeit).</summary>
    public static EventDraft DraftFor(TodoItem todo, string calendarId, DateOnly date, TimeOnly start, int minutes)
    {
        ArgumentNullException.ThrowIfNull(todo);
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        var end = date.ToDateTime(start).AddMinutes(minutes);
        return new EventDraft
        {
            Title = todo.Title,
            Notes = string.IsNullOrWhiteSpace(todo.Notes) ? NoteFooter : todo.Notes.Trim() + "\n\n" + NoteFooter,
            CalendarId = calendarId,
            StartDate = date,
            StartTime = start,
            EndDate = DateOnly.FromDateTime(end),
            EndTime = TimeOnly.FromDateTime(end),
        };
    }

    /// <summary>Offene Aufgaben, die an <paramref name="day"/> fällig sind, aber noch keinen Termin haben (für die Kalenderansicht).</summary>
    public static IReadOnlyList<TodoItem> DueWithoutPlan(IEnumerable<TodoItem> items, DateOnly day)
        => [.. items.Where(t => !t.IsDone && t.DueDate == day && t.Plan is null).OrderBy(t => t.Priority.Rank()).ThenBy(t => t.DueTime ?? TimeOnly.MaxValue)];

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
    }

    private static DateTimeOffset RoundUp(DateTimeOffset utc)
    {
        var step = TimeSpan.FromMinutes(StepMinutes).Ticks;
        var ticks = (utc.UtcTicks + step - 1) / step * step;
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}

using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Todos;

/// <summary>
/// Eine Aufgabe ist als Termin im Kalender eingeplant (Zeitblock). Der Termin liegt in einem eigenen Kalender und
/// wurde über <see cref="CalendarEditing.OwnEventWriter"/> angelegt; hier steht nur der Verweis darauf.
/// </summary>
public sealed record TodoPlan
{
    public TodoPlan(string calendarId, string eventId, DateTimeOffset startUtc, int minutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(calendarId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        CalendarId = calendarId;
        EventId = eventId;
        StartUtc = Guard.Utc(startUtc, nameof(startUtc));
        Minutes = minutes;
    }

    public string CalendarId { get; }

    public string EventId { get; }

    public DateTimeOffset StartUtc { get; }

    public int Minutes { get; }

    public DateTimeOffset EndUtc => StartUtc.AddMinutes(Minutes);
}

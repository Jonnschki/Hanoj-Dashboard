namespace LifeDashboard.Core.CalendarEditing;

/// <summary>
/// Eingaben des Formulars „Termin“ in der Ortszeit des Nutzers (noch nicht geprüft, noch nicht UTC).
/// Bewusst eine veränderbare Klasse, damit die Weboberfläche direkt darauf binden kann.
/// Umgerechnet und geprüft wird ausschließlich in <see cref="EventEditor.Build"/>.
/// </summary>
public sealed class EventDraft
{
    /// <summary>Höchstlänge des Titels (Google und Outlook erlauben mehr, mehr braucht es nicht).</summary>
    public const int MaxTitleLength = 255;

    /// <summary>Höchstlänge von Ort und Notizen.</summary>
    public const int MaxTextLength = 4000;

    public string Title { get; set; } = string.Empty;

    public string? Location { get; set; }

    public string? Notes { get; set; }

    /// <summary>Zielkalender (<see cref="Domain.CalendarInfo.Id"/>).</summary>
    public string? CalendarId { get; set; }

    public bool IsAllDay { get; set; }

    public DateOnly StartDate { get; set; }

    public TimeOnly StartTime { get; set; }

    /// <summary>Enddatum. Bei ganztägigen Terminen INKLUSIVE (so, wie Menschen es eingeben).</summary>
    public DateOnly EndDate { get; set; }

    public TimeOnly EndTime { get; set; }

    /// <summary>Verschiebt den Beginn auf ein anderes Datum, das Ende wandert mit (Dauer bleibt).</summary>
    public void ChangeStartDate(DateOnly date)
    {
        var days = date.DayNumber - StartDate.DayNumber;
        StartDate = date;
        EndDate = EndDate.AddDays(days);
    }

    /// <summary>Verschiebt die Startzeit, das Ende wandert mit (Dauer bleibt, auch über Mitternacht).</summary>
    public void ChangeStartTime(TimeOnly time)
    {
        var start = StartDate.ToDateTime(StartTime);
        var duration = EndDate.ToDateTime(EndTime) - start;
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.FromHours(1);
        }

        var newStart = StartDate.ToDateTime(time);
        var newEnd = newStart + duration;
        StartTime = time;
        EndDate = DateOnly.FromDateTime(newEnd);
        EndTime = TimeOnly.FromDateTime(newEnd);
    }
}

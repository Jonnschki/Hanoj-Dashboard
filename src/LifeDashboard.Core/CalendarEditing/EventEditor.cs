using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.CalendarEditing;

/// <summary>Darf ein Termin im Dashboard bearbeitet werden?</summary>
public enum EventEditability
{
    /// <summary>Eigenes Original in einem eigenen Kalender: bearbeiten und löschen erlaubt.</summary>
    Editable,

    /// <summary>Kalender gehört nicht dem Nutzer (geteilt oder ICS-Abo): nur ansehen.</summary>
    ReadOnlyCalendar,

    /// <summary>Spiegelung der App (trägt einen <see cref="OriginMarker"/>): der nächste Sync würde Änderungen überschreiben.</summary>
    Mirror,
}

/// <summary>
/// Regeln für „Termine im Dashboard anlegen und bearbeiten“: welche Kalender beschreibbar sind, welche Termine
/// bearbeitet werden dürfen, Standardwerte und die Umrechnung der Ortszeit-Eingaben nach UTC.
/// Termine, die hier entstehen, sind normale Originale OHNE Herkunftsmarker – der Sync spiegelt sie wie jeden anderen Termin.
/// </summary>
public static class EventEditor
{
    /// <summary>Uhrzeiten für ganztägige Termine, falls „ganztägig“ wieder ausgeschaltet wird.</summary>
    private static readonly TimeOnly DefaultStart = new(9, 0);

    /// <summary>Nur eigene Kalender (nie geteilte, nie ICS-Abos).</summary>
    public static IReadOnlyList<CalendarInfo> WritableCalendars(IEnumerable<CalendarInfo> calendars)
        => calendars.Where(c => c.IsWritable && c.Provider != ProviderKind.Ics).ToList();

    /// <summary>
    /// Vorauswahl für „Neuer Termin“: zuletzt genutzter Kalender, sonst der erste eigene, der nicht
    /// <paramref name="avoidCalendarId"/> ist (z. B. der Sport-Zielkalender). Null, wenn es keinen eigenen Kalender gibt.
    /// </summary>
    public static string? DefaultCalendarId(IReadOnlyList<CalendarInfo> writable, string? lastUsedId, string? avoidCalendarId = null)
    {
        ArgumentNullException.ThrowIfNull(writable);
        if (lastUsedId is not null && writable.Any(c => c.Id == lastUsedId))
        {
            return lastUsedId;
        }

        return (writable.FirstOrDefault(c => c.Id != avoidCalendarId) ?? writable.FirstOrDefault())?.Id;
    }

    /// <summary>Prüft, ob ein Termin im Dashboard bearbeitet (und gelöscht) werden darf.</summary>
    public static EventEditability Editability(CalendarInfo calendar, CalendarEvent calendarEvent)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(calendarEvent);
        if (!calendar.IsWritable || calendar.Provider == ProviderKind.Ics)
        {
            return EventEditability.ReadOnlyCalendar;
        }

        return calendarEvent.IsAppGenerated ? EventEditability.Mirror : EventEditability.Editable;
    }

    /// <summary>Kurzer Hinweis, warum ein Termin nur angesehen werden kann (null, wenn er bearbeitbar ist).</summary>
    public static string? ReadOnlyHint(EventEditability editability) => editability switch
    {
        EventEditability.ReadOnlyCalendar => "Dieser Kalender gehört nicht dir (geteilt oder abonniert). Termine darin kannst du hier nur ansehen.",
        EventEditability.Mirror => "Das ist eine Spiegelung, die der Sync angelegt hat. Bitte das Original ändern – Änderungen hier würde der nächste Sync überschreiben.",
        _ => null,
    };

    /// <summary>Neuer Termin: nächste volle Stunde (Ortszeit), Dauer 1 Stunde.</summary>
    public static EventDraft NewDraft(DateTimeOffset nowUtc, TimeZoneInfo zone, string? calendarId)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime;
        var start = new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, DateTimeKind.Unspecified).AddHours(1);
        var end = start.AddHours(1);
        return new EventDraft
        {
            CalendarId = calendarId,
            StartDate = DateOnly.FromDateTime(start),
            StartTime = TimeOnly.FromDateTime(start),
            EndDate = DateOnly.FromDateTime(end),
            EndTime = TimeOnly.FromDateTime(end),
        };
    }

    /// <summary>Formular aus einem bestehenden Termin (Zeiten in Ortszeit).</summary>
    public static EventDraft DraftFrom(CalendarEvent calendarEvent, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        ArgumentNullException.ThrowIfNull(zone);
        var draft = new EventDraft
        {
            Title = calendarEvent.Title,
            Location = calendarEvent.Location,
            Notes = calendarEvent.Description,
            CalendarId = calendarEvent.CalendarId,
        };

        switch (calendarEvent.Schedule)
        {
            case AllDaySchedule a:
                draft.IsAllDay = true;
                draft.StartDate = a.StartDate;
                draft.EndDate = a.EndDateExclusive.AddDays(-1);
                draft.StartTime = DefaultStart;
                draft.EndTime = DefaultStart.AddHours(1);
                break;
            case TimedSchedule t:
                var start = TimeZoneInfo.ConvertTime(t.StartUtc, zone).DateTime;
                var end = TimeZoneInfo.ConvertTime(t.EndUtc, zone).DateTime;
                draft.StartDate = DateOnly.FromDateTime(start);
                draft.StartTime = TimeOnly.FromDateTime(start);
                draft.EndDate = DateOnly.FromDateTime(end);
                draft.EndTime = TimeOnly.FromDateTime(end);
                break;
        }

        return draft;
    }

    /// <summary>
    /// Prüft das Formular und baut daraus den Termin (Zeiten in UTC, Zeitzone separat).
    /// Mit <paramref name="existing"/> wird ein bestehender Termin geändert: Sichtbarkeit und „Anzeigen als“ bleiben erhalten.
    /// </summary>
    public static Result<CalendarEvent> Build(EventDraft draft, CalendarInfo calendar, TimeZoneInfo zone, DateTimeOffset nowUtc, CalendarEvent? existing = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(zone);

        if (!calendar.IsWritable || calendar.Provider == ProviderKind.Ics)
        {
            return Fail("event.calendar", "In diesen Kalender kann nicht geschrieben werden. Bitte einen eigenen Kalender wählen.");
        }

        if (existing is not null)
        {
            if (existing.CalendarId != calendar.Id)
            {
                return Fail("event.calendar", "Der Kalender eines bestehenden Termins kann hier nicht gewechselt werden.");
            }

            if (Editability(calendar, existing) != EventEditability.Editable)
            {
                return Fail("event.readonly", ReadOnlyHint(Editability(calendar, existing))!);
            }
        }

        var title = Clean(draft.Title);
        if (title is null)
        {
            return Fail("event.title", "Bitte einen Titel eingeben.");
        }

        if (title.Length > EventDraft.MaxTitleLength)
        {
            return Fail("event.title", $"Der Titel ist zu lang (höchstens {EventDraft.MaxTitleLength} Zeichen).");
        }

        var location = Clean(draft.Location);
        var notes = Clean(draft.Notes);
        if (location?.Length > EventDraft.MaxTextLength || notes?.Length > EventDraft.MaxTextLength)
        {
            return Fail("event.text", $"Ort und Notizen dürfen höchstens {EventDraft.MaxTextLength} Zeichen haben.");
        }

        var schedule = BuildSchedule(draft, zone);
        if (schedule.IsFailure)
        {
            return Result.Failure<CalendarEvent>(schedule.Error);
        }

        if (existing is null)
        {
            return Result.Success(new CalendarEvent(
                string.Empty,
                calendar.Id,
                title,
                notes,
                location,
                schedule.Value,
                EventVisibility.Normal,
                ShowAs.Busy,
                Guard.Utc(nowUtc, nameof(nowUtc))));
        }

        // Url = null: Die Provider liefern dort den Web-Link des Termins; er darf nicht als Beschreibung zurückgeschrieben werden.
        // Origin bleibt null – bearbeitet werden nur Originale.
        return Result.Success(existing with
        {
            Title = title,
            Description = notes,
            Location = location,
            Schedule = schedule.Value,
            Url = null,
            Origin = null,
        });
    }

    /// <summary>IANA-Name der Zeitzone (Google und die Ledger-Hashes erwarten IANA, Windows liefert eigene Namen).</summary>
    public static string TimeZoneId(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.HasIanaId)
        {
            return zone.Id;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
    }

    private static Result<EventSchedule> BuildSchedule(EventDraft draft, TimeZoneInfo zone)
    {
        if (draft.IsAllDay)
        {
            return draft.EndDate < draft.StartDate
                ? Result.Failure<EventSchedule>(new Error("event.time", "Das Ende liegt vor dem Beginn."))
                : Result.Success<EventSchedule>(new AllDaySchedule(draft.StartDate, draft.EndDate.AddDays(1)));
        }

        var localStart = draft.StartDate.ToDateTime(draft.StartTime, DateTimeKind.Unspecified);
        var localEnd = draft.EndDate.ToDateTime(draft.EndTime, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(localStart) || zone.IsInvalidTime(localEnd))
        {
            return Result.Failure<EventSchedule>(new Error("event.time", "Diese Uhrzeit gibt es wegen der Zeitumstellung an dem Tag nicht. Bitte eine andere wählen."));
        }

        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, zone), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localEnd, zone), TimeSpan.Zero);
        if (endUtc <= startUtc)
        {
            return Result.Failure<EventSchedule>(new Error("event.time", "Das Ende muss nach dem Beginn liegen."));
        }

        return Result.Success<EventSchedule>(new TimedSchedule(startUtc, endUtc, TimeZoneId(zone)));
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static Result<CalendarEvent> Fail(string code, string message) => Result.Failure<CalendarEvent>(new Error(code, message));
}

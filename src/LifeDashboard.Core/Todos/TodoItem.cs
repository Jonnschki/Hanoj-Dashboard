using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Todos;

/// <summary>
/// Eine Aufgabe des Benutzers. Fälligkeit ist ein lokaler Tag, optional mit Uhrzeit (dann gibt es eine Push-Erinnerung).
/// </summary>
public sealed record TodoItem(string Id, string Title, DateOnly? DueDate, TimeOnly? DueTime, DateTimeOffset CreatedUtc)
{
    public const int MaxTitleLength = 200;

    /// <summary>Höchstlänge des Listennamens („Arbeit“, „Einkauf“).</summary>
    public const int MaxListLength = 40;

    /// <summary>Höchstlänge der Notizen.</summary>
    public const int MaxNotesLength = 2000;

    /// <summary>Erledigt seit (null = offen).</summary>
    public DateTimeOffset? DoneUtc { get; init; }

    /// <summary>Erinnerung zur Uhrzeit schon verschickt.</summary>
    public bool ReminderSent { get; init; }

    /// <summary>Wiederholung (Standard: keine).</summary>
    public TodoRepeat Repeat { get; init; } = TodoRepeat.None;

    /// <summary>Bezugsdatum der Serie (Wochentag bzw. Tag im Monat); bleibt beim Verschieben einzelner Termine gleich.</summary>
    public DateOnly? RepeatAnchor { get; init; }

    /// <summary>Liste bzw. Projekt (null = keine).</summary>
    public string? ListName { get; init; }

    /// <summary>Wichtigkeit (Standard: normal).</summary>
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Notizen (optional).</summary>
    public string? Notes { get; init; }

    /// <summary>Als Termin im Kalender eingeplant (null = nicht eingeplant).</summary>
    public TodoPlan? Plan { get; init; }

    public bool IsDone => DoneUtc is not null;

    public bool IsRecurring => Repeat != TodoRepeat.None && DueDate is not null;

    /// <summary>Fälliger Zeitpunkt in UTC, nur mit Datum und Uhrzeit.</summary>
    public DateTimeOffset? DueUtc(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (DueDate is not { } date || DueTime is not { } time)
        {
            return null;
        }

        var local = date.ToDateTime(time);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30); // Uhrzeit in der Sommerzeit-Lücke: auf die nächste gültige schieben
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    /// <summary>Neue Aufgabe mit geprüftem Titel. Eine Uhrzeit und eine Wiederholung brauchen ein Datum.</summary>
    public static Result<TodoItem> Create(string? title, DateOnly? dueDate, TimeOnly? dueTime, DateTimeOffset nowUtc, TodoRepeat repeat = TodoRepeat.None)
        => Validate(title, dueDate, dueTime, repeat) is { } error
            ? Result<TodoItem>.Failure(error)
            : Result<TodoItem>.Success(new TodoItem(Guid.NewGuid().ToString("N"), title!.Trim(), dueDate, dueTime, nowUtc)
            {
                Repeat = repeat,
                RepeatAnchor = repeat == TodoRepeat.None ? null : dueDate,
            });

    /// <summary>
    /// Neuer Titel, neue Fälligkeit bzw. Wiederholung (<paramref name="repeat"/> null = unverändert, <see cref="TodoRepeat.None"/>
    /// beendet die Serie). Eine geänderte Fälligkeit erinnert erneut und wird neues Bezugsdatum der Serie.
    /// </summary>
    public Result<TodoItem> Edit(string? title, DateOnly? dueDate, TimeOnly? dueTime, TodoRepeat? repeat = null)
    {
        var newRepeat = repeat ?? Repeat;
        if (Validate(title, dueDate, dueTime, newRepeat) is { } error)
        {
            return Result<TodoItem>.Failure(error);
        }

        var keepAnchor = newRepeat == Repeat && dueDate == DueDate && RepeatAnchor is not null;
        return Result<TodoItem>.Success(this with
        {
            Title = title!.Trim(),
            DueDate = dueDate,
            DueTime = dueTime,
            Repeat = newRepeat,
            RepeatAnchor = newRepeat == TodoRepeat.None ? null : keepAnchor ? RepeatAnchor : dueDate,
            ReminderSent = ReminderSent && dueDate == DueDate && dueTime == DueTime,
        });
    }

    /// <summary>Verschiebt nur diesen Termin (z. B. „Morgen“); die Serie behält ihren Rhythmus.</summary>
    public TodoItem MoveTo(DateOnly dueDate) => this with
    {
        DueDate = dueDate,
        RepeatAnchor = Repeat == TodoRepeat.None ? null : RepeatAnchor ?? DueDate ?? dueDate,
        ReminderSent = ReminderSent && dueDate == DueDate,
    };

    /// <summary>
    /// Hakt die Aufgabe ab. Bei einer Serie wird dieser Termin als eigene erledigte Aufgabe festgehalten und die Serie
    /// rückt auf den nächsten Termin, der nicht in der Vergangenheit liegt (keine Flut nachzuholender Kopien).
    /// </summary>
    public TodoCompletion Complete(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!IsRecurring)
        {
            return new TodoCompletion(this with { DoneUtc = nowUtc }, null);
        }

        var done = this with { Id = Guid.NewGuid().ToString("N"), Repeat = TodoRepeat.None, RepeatAnchor = null, DoneUtc = nowUtc };
        return new TodoCompletion(done, NextOccurrence(nowUtc, zone));
    }

    /// <summary>Überspringt diesen Termin einer Serie ohne ihn abzuhaken; null bei einmaligen Aufgaben.</summary>
    public TodoItem? Skip(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return IsRecurring ? NextOccurrence(nowUtc, zone) : null;
    }

    private TodoItem NextOccurrence(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).Date);
        var due = DueDate!.Value;
        var anchor = RepeatAnchor ?? due;

        // Lange überfällig: erst ab gestern weiterzählen, statt jeden verpassten Termin einzeln durchzugehen.
        var date = due > today.AddDays(-1) ? due : today.AddDays(-1);
        TodoItem next;
        do
        {
            date = TodoRecurrence.Next(Repeat, anchor, date);
            next = this with { DueDate = date, RepeatAnchor = anchor, ReminderSent = false, DoneUtc = null, Plan = null };
        }
        while (date < today || next.DueUtc(zone) <= nowUtc);

        return next;
    }

    /// <summary>Liste, Wichtigkeit und Notizen setzen (leere Texte = keine).</summary>
    public Result<TodoItem> WithDetails(string? listName, TodoPriority priority, string? notes)
    {
        var list = Clean(listName)?.TrimStart('#');
        var text = Clean(notes);
        if (!Enum.IsDefined(priority))
        {
            return Result<TodoItem>.Failure(new Error("todo.priority", "Unbekannte Wichtigkeit."));
        }

        if (list?.Length > MaxListLength)
        {
            return Result<TodoItem>.Failure(new Error("todo.list", $"Der Listenname darf höchstens {MaxListLength} Zeichen haben."));
        }

        if (text?.Length > MaxNotesLength)
        {
            return Result<TodoItem>.Failure(new Error("todo.notes", $"Notizen dürfen höchstens {MaxNotesLength} Zeichen haben."));
        }

        return Result<TodoItem>.Success(this with { ListName = string.IsNullOrEmpty(list) ? null : list, Priority = priority, Notes = text });
    }

    /// <summary>
    /// Als Termin eingeplant: Der Tag des Termins wird zur Fälligkeit (eine Uhrzeit-Erinnerung bleibt nur, wenn der Tag gleich bleibt).
    /// </summary>
    public TodoItem PlannedAs(TodoPlan plan, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(zone);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(plan.StartUtc, zone).Date);
        var moved = day == DueDate ? this : MoveTo(day) with { DueTime = null };
        return moved with { Plan = plan };
    }

    /// <summary>Verweis auf den Kalendertermin entfernen (der Termin selbst wird woanders gelöscht).</summary>
    public TodoItem Unplanned() => this with { Plan = null };

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static Error? Validate(string? title, DateOnly? dueDate, TimeOnly? dueTime, TodoRepeat repeat)
    {
        if (!Enum.IsDefined(repeat))
        {
            return new Error("todo.repeat", "Unbekannte Wiederholung.");
        }

        if (repeat != TodoRepeat.None && dueDate is null)
        {
            return new Error("todo.repeat", "Eine Wiederholung braucht ein Datum.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return new Error("todo.title", "Bitte einen Titel eingeben.");
        }

        if (title.Trim().Length > MaxTitleLength)
        {
            return new Error("todo.title", $"Der Titel darf höchstens {MaxTitleLength} Zeichen haben.");
        }

        return dueTime is not null && dueDate is null ? new Error("todo.due", "Eine Uhrzeit braucht auch ein Datum.") : null;
    }
}

/// <summary>Ergebnis von <see cref="TodoItem.Complete"/>: der erledigte Termin und bei Serien der nächste.</summary>
public sealed record TodoCompletion(TodoItem Done, TodoItem? Next);

/// <summary>Aufgaben für Anzeige, Digest und Erinnerungen geordnet.</summary>
public sealed record TodoAgenda(
    IReadOnlyList<TodoItem> Overdue,
    IReadOnlyList<TodoItem> Today,
    IReadOnlyList<TodoItem> Upcoming,
    IReadOnlyList<TodoItem> Someday,
    IReadOnlyList<TodoItem> RecentlyDone)
{
    /// <summary>Erledigte bleiben so lange sichtbar.</summary>
    public static readonly TimeSpan DoneVisibleFor = TimeSpan.FromDays(7);

    /// <summary>Wie lange nach der Uhrzeit eine Erinnerung noch nachgeholt wird (z. B. nach einem Neustart).</summary>
    public static readonly TimeSpan ReminderCatchUp = TimeSpan.FromHours(2);

    /// <summary>Offen und heute oder früher fällig.</summary>
    public IReadOnlyList<TodoItem> DueNow => [.. Overdue, .. Today];

    public int OpenCount => Overdue.Count + Today.Count + Upcoming.Count + Someday.Count;

    public static TodoAgenda From(IEnumerable<TodoItem> items, DateOnly today, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(items);
        var all = items.ToList();
        var open = all.Where(t => !t.IsDone).ToList();
        static IOrderedEnumerable<TodoItem> ByDue(IEnumerable<TodoItem> list)
            => list.OrderBy(t => t.DueDate).ThenBy(t => t.Priority.Rank()).ThenBy(t => t.DueTime ?? TimeOnly.MaxValue).ThenBy(t => t.CreatedUtc);

        return new TodoAgenda(
            [.. ByDue(open.Where(t => t.DueDate < today))],
            [.. ByDue(open.Where(t => t.DueDate == today))],
            [.. ByDue(open.Where(t => t.DueDate > today))],
            [.. open.Where(t => t.DueDate is null).OrderBy(t => t.Priority.Rank()).ThenBy(t => t.CreatedUtc)],
            [.. all.Where(t => t.DoneUtc > nowUtc - DoneVisibleFor).OrderByDescending(t => t.DoneUtc)]);
    }

    /// <summary>Offene Aufgaben mit Uhrzeit, die jetzt fällig sind und noch keine Erinnerung bekommen haben.</summary>
    public static IReadOnlyList<TodoItem> RemindersDue(IEnumerable<TodoItem> items, DateTimeOffset nowUtc, TimeZoneInfo zone)
        => [.. items.Where(t => !t.IsDone && !t.ReminderSent && t.DueUtc(zone) is { } due && due <= nowUtc && due > nowUtc - ReminderCatchUp)];

    /// <summary>Kurzzeile für Push und Digest, null ohne fällige Aufgaben.</summary>
    public string? DigestLine()
    {
        if (DueNow.Count == 0)
        {
            return null;
        }

        var titles = string.Join(", ", DueNow.Take(3).Select(t => t.Title.Length > 40 ? t.Title[..39] + "…" : t.Title));
        var more = DueNow.Count > 3 ? $" +{DueNow.Count - 3}" : string.Empty;
        var overdue = Overdue.Count > 0 ? $" ({Overdue.Count} überfällig)" : string.Empty;
        return $"Aufgaben: {DueNow.Count} fällig{overdue} · {titles}{more}";
    }
}

using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Todos;

/// <summary>
/// Eine Aufgabe des Benutzers. Fälligkeit ist ein lokaler Tag, optional mit Uhrzeit (dann gibt es eine Push-Erinnerung).
/// </summary>
public sealed record TodoItem(string Id, string Title, DateOnly? DueDate, TimeOnly? DueTime, DateTimeOffset CreatedUtc)
{
    public const int MaxTitleLength = 200;

    /// <summary>Erledigt seit (null = offen).</summary>
    public DateTimeOffset? DoneUtc { get; init; }

    /// <summary>Erinnerung zur Uhrzeit schon verschickt.</summary>
    public bool ReminderSent { get; init; }

    public bool IsDone => DoneUtc is not null;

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

    /// <summary>Neue Aufgabe mit geprüftem Titel. Eine Uhrzeit braucht ein Datum.</summary>
    public static Result<TodoItem> Create(string? title, DateOnly? dueDate, TimeOnly? dueTime, DateTimeOffset nowUtc)
        => Validate(title, dueDate, dueTime) is { } error
            ? Result<TodoItem>.Failure(error)
            : Result<TodoItem>.Success(new TodoItem(Guid.NewGuid().ToString("N"), title!.Trim(), dueDate, dueTime, nowUtc));

    /// <summary>Neuer Titel bzw. neue Fälligkeit; eine geänderte Fälligkeit erinnert erneut.</summary>
    public Result<TodoItem> Edit(string? title, DateOnly? dueDate, TimeOnly? dueTime)
        => Validate(title, dueDate, dueTime) is { } error
            ? Result<TodoItem>.Failure(error)
            : Result<TodoItem>.Success(this with
            {
                Title = title!.Trim(),
                DueDate = dueDate,
                DueTime = dueTime,
                ReminderSent = ReminderSent && dueDate == DueDate && dueTime == DueTime,
            });

    private static Error? Validate(string? title, DateOnly? dueDate, TimeOnly? dueTime)
    {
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
            => list.OrderBy(t => t.DueDate).ThenBy(t => t.DueTime ?? TimeOnly.MaxValue).ThenBy(t => t.CreatedUtc);

        return new TodoAgenda(
            [.. ByDue(open.Where(t => t.DueDate < today))],
            [.. ByDue(open.Where(t => t.DueDate == today))],
            [.. ByDue(open.Where(t => t.DueDate > today))],
            [.. open.Where(t => t.DueDate is null).OrderBy(t => t.CreatedUtc)],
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

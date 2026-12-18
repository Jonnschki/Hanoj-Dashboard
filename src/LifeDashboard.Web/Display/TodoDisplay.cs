using System.Globalization;
using LifeDashboard.Core.Todos;

namespace LifeDashboard.Web.Display;

/// <summary>Fälligkeit einer Aufgabe als kurzer Text ("Heute 14:00", "Morgen", "Mo 15.12.", "seit 2 Tagen").</summary>
public static class TodoDisplay
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    public static string Due(TodoItem todo, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (todo.DueDate is not { } date)
        {
            return "ohne Datum";
        }

        var time = todo.DueTime is { } t ? " " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;
        var days = date.DayNumber - today.DayNumber;
        return days switch
        {
            0 => "Heute" + time,
            1 => "Morgen" + time,
            -1 => "Gestern" + time,
            < -1 => $"seit {-days} Tagen",
            < 7 => date.ToString("ddd", De).TrimEnd('.') + time,
            _ => date.ToString("ddd dd.MM.", De).Replace("..", ".", StringComparison.Ordinal) + time,
        };
    }

    /// <summary>Auswahl beim Anlegen und Bearbeiten, in dieser Reihenfolge.</summary>
    public static IReadOnlyList<(TodoRepeat Repeat, string Label)> RepeatChoices { get; } =
    [
        (TodoRepeat.None, "Nie"),
        (TodoRepeat.Daily, "Täglich"),
        (TodoRepeat.Weekdays, "Werktags (Mo–Fr)"),
        (TodoRepeat.Weekly, "Wöchentlich"),
        (TodoRepeat.Monthly, "Monatlich"),
    ];

    /// <summary>Kurzer Hinweis auf die Wiederholung ("täglich", "jeden Di", "monatlich am 31."), null ohne.</summary>
    public static string? Repeat(TodoItem todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (!todo.IsRecurring)
        {
            return null;
        }

        var anchor = todo.RepeatAnchor ?? todo.DueDate!.Value;
        return todo.Repeat switch
        {
            TodoRepeat.Daily => "täglich",
            TodoRepeat.Weekdays => "Mo–Fr",
            TodoRepeat.Weekly => "jeden " + anchor.ToString("ddd", De).TrimEnd('.'),
            TodoRepeat.Monthly => $"monatlich am {anchor.Day}.",
            _ => null,
        };
    }

    /// <summary>Tag und Uhrzeit kurz ("Heute 15:00", "Morgen 09:30", "Fr 19.12. 14:00").</summary>
    public static string Slot(DateTimeOffset utc, TimeZoneInfo zone, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        var date = DateOnly.FromDateTime(local.Date);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (date.DayNumber - today.DayNumber) switch
        {
            0 => "Heute " + time,
            1 => "Morgen " + time,
            _ => date.ToString("ddd dd.MM.", De).Replace("..", ".", StringComparison.Ordinal) + " " + time,
        };
    }

    /// <summary>Eingeplanter Termin ("Heute 14:00–14:30"), null ohne.</summary>
    public static string? Plan(TodoItem todo, TimeZoneInfo zone, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(todo);
        ArgumentNullException.ThrowIfNull(zone);
        return todo.Plan is { } plan
            ? Slot(plan.StartUtc, zone, today) + "–" + TimeZoneInfo.ConvertTime(plan.EndUtc, zone).ToString("HH:mm", CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>Dauer kurz ("30 Min.", "1 Std.", "1½ Std.").</summary>
    public static string Duration(int minutes) => minutes switch
    {
        < 60 => $"{minutes} Min.",
        60 => "1 Std.",
        90 => "1½ Std.",
        _ when minutes % 60 == 0 => $"{minutes / 60} Std.",
        _ => $"{minutes / 60} Std. {minutes % 60} Min.",
    };

    /// <summary>Auswahl der Wichtigkeit, in dieser Reihenfolge.</summary>
    public static IReadOnlyList<(TodoPriority Priority, string Label)> PriorityChoices { get; } =
    [
        (TodoPriority.High, "⭐ Wichtig"),
        (TodoPriority.Normal, "Normal"),
        (TodoPriority.Low, "Unwichtig"),
    ];
}

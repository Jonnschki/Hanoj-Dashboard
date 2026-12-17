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
}

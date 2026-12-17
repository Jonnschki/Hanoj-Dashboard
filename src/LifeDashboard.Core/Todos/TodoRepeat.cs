namespace LifeDashboard.Core.Todos;

/// <summary>Wie oft sich eine Aufgabe wiederholt. Wird als Text gespeichert, Namen also nicht ändern.</summary>
public enum TodoRepeat
{
    /// <summary>Einmalige Aufgabe (Standard).</summary>
    None,

    /// <summary>Jeden Tag.</summary>
    Daily,

    /// <summary>Montag bis Freitag.</summary>
    Weekdays,

    /// <summary>Jede Woche am Wochentag des Bezugsdatums.</summary>
    Weekly,

    /// <summary>Jeden Monat am Tag des Bezugsdatums; 29. bis 31. fallen in kürzeren Monaten auf den Monatsletzten.</summary>
    Monthly,
}

/// <summary>Berechnet die Termine einer wiederkehrenden Aufgabe (reine Kalendertage, ohne Uhrzeit).</summary>
public static class TodoRecurrence
{
    /// <summary>
    /// Erster Termin der Serie nach <paramref name="after"/>. <paramref name="anchor"/> ist das Bezugsdatum der Serie
    /// (liefert Wochentag bzw. Tag im Monat), damit ein verschobener Termin die Serie nicht verschiebt.
    /// </summary>
    public static DateOnly Next(TodoRepeat repeat, DateOnly anchor, DateOnly after)
    {
        switch (repeat)
        {
            case TodoRepeat.Daily:
                return after.AddDays(1);
            case TodoRepeat.Weekdays:
                var day = after.AddDays(1);
                while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                {
                    day = day.AddDays(1);
                }

                return day;
            case TodoRepeat.Weekly:
                var days = ((int)anchor.DayOfWeek - (int)after.DayOfWeek + 7) % 7;
                return after.AddDays(days == 0 ? 7 : days);
            case TodoRepeat.Monthly:
                var inMonth = DayInMonth(after.Year, after.Month, anchor.Day);
                if (inMonth > after)
                {
                    return inMonth;
                }

                var nextMonth = after.AddMonths(1);
                return DayInMonth(nextMonth.Year, nextMonth.Month, anchor.Day);
            default:
                throw new ArgumentOutOfRangeException(nameof(repeat), repeat, "Keine Wiederholung.");
        }
    }

    private static DateOnly DayInMonth(int year, int month, int day)
        => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
}

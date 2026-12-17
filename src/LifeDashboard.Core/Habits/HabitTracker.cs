using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Habits;

/// <summary>Ein Tag in der Punktreihe.</summary>
public sealed record HabitDay(DateOnly Date, bool Done);

/// <summary>Eine Woche (ab Montag) mit Anzahl der erledigten Tage und dem Ziel.</summary>
public sealed record HabitWeek(DateOnly WeekStart, int Count, int Goal)
{
    public bool GoalMet => Count >= Goal;
}

/// <summary>Stand einer Gewohnheit an einem Tag: heute erledigt, Woche, Serie, Punktreihen.</summary>
public sealed record HabitStatus(
    Habit Habit,
    DateOnly Today,
    bool DoneToday,
    bool DoneYesterday,
    HabitWeek ThisWeek,
    int Streak,
    IReadOnlyList<HabitDay> LastDays,
    IReadOnlyList<HabitWeek> LastWeeks)
{
    /// <summary>Heute noch zu tun: nicht abgehakt und (bei X-mal pro Woche) das Wochenziel noch offen.</summary>
    public bool IsOpenToday => !DoneToday && !(Habit.Frequency == HabitFrequency.Weekly && ThisWeek.GoalMet);

    /// <summary>"5 Tage" bzw. "3 Wochen", leer ohne Serie.</summary>
    public string StreakText => Streak == 0
        ? string.Empty
        : Habit.Frequency == HabitFrequency.Daily
            ? $"{Streak} {(Streak == 1 ? "Tag" : "Tage")}"
            : $"{Streak} {(Streak == 1 ? "Woche" : "Wochen")}";
}

/// <summary>Ergebnis einer Gewohnheit in einer bestimmten Woche (Wochenrückblick).</summary>
public sealed record HabitWeekResult(Habit Habit, int Count, int Goal)
{
    public bool GoalMet => Count >= Goal;
}

/// <summary>Auswertung der Gewohnheiten: Serien, Wochenziele, Digest-Zeile. Wochen beginnen am Montag.</summary>
public static class HabitTracker
{
    /// <summary>So viele Tage zeigt die Punktreihe (täglich).</summary>
    public const int DayRow = 7;

    /// <summary>So viele Wochen zeigt die Punktreihe (X-mal pro Woche).</summary>
    public const int WeekRow = 4;

    /// <summary>Montag der Woche, in der <paramref name="date"/> liegt.</summary>
    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>Heutiger Tag in der Zeitzone des Benutzers.</summary>
    public static DateOnly Today(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime);
    }

    /// <summary>Abhaken geht nur für heute und gestern (falls man es vergessen hat).</summary>
    public static Result CanToggle(DateOnly date, DateOnly today)
        => date == today || date == today.AddDays(-1)
            ? Result.Success()
            : Result.Failure(new Error("habit.date", "Abhaken geht nur für heute und gestern."));

    /// <summary>Stand aller aktiven Gewohnheiten, in der eingestellten Reihenfolge.</summary>
    public static IReadOnlyList<HabitStatus> Evaluate(IEnumerable<Habit> habits, IEnumerable<HabitCheck> checks, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(habits);
        ArgumentNullException.ThrowIfNull(checks);
        var byHabit = checks.GroupBy(c => c.HabitId).ToDictionary(g => g.Key, g => g.Select(c => c.Date).ToHashSet());
        return [.. Ordered(habits.Where(h => !h.IsArchived))
            .Select(h => Evaluate(h, byHabit.TryGetValue(h.Id, out var dates) ? dates : [], today))];
    }

    /// <summary>Stand einer Gewohnheit. Häkchen nach <paramref name="today"/> zählen nicht.</summary>
    public static HabitStatus Evaluate(Habit habit, IEnumerable<DateOnly> checks, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(habit);
        ArgumentNullException.ThrowIfNull(checks);
        var done = checks.Where(d => d <= today).ToHashSet();
        var goal = habit.WeeklyGoal;
        var thisWeek = WeekStart(today);

        HabitWeek Week(DateOnly start) => new(start, done.Count(d => d >= start && d < start.AddDays(7)), goal);

        var streak = 0;
        if (habit.Frequency == HabitFrequency.Daily)
        {
            // Heute noch offen bricht die Serie nicht: dann ab gestern zählen.
            for (var day = done.Contains(today) ? today : today.AddDays(-1); done.Contains(day); day = day.AddDays(-1))
            {
                streak++;
            }
        }
        else if (done.Count > 0)
        {
            // Laufende Woche zählt erst, wenn ihr Ziel erreicht ist; sonst ab der Vorwoche zählen.
            var earliest = WeekStart(done.Min());
            for (var week = Week(thisWeek).GoalMet ? thisWeek : thisWeek.AddDays(-7); week >= earliest && Week(week).GoalMet; week = week.AddDays(-7))
            {
                streak++;
            }
        }

        return new HabitStatus(
            habit,
            today,
            done.Contains(today),
            done.Contains(today.AddDays(-1)),
            Week(thisWeek),
            streak,
            [.. Enumerable.Range(0, DayRow).Select(i => today.AddDays(i - DayRow + 1)).Select(d => new HabitDay(d, done.Contains(d)))],
            [.. Enumerable.Range(0, WeekRow).Select(i => Week(thisWeek.AddDays((i - WeekRow + 1) * 7)))]);
    }

    /// <summary>Kurzzeile für Digest und Push ("Gewohnheiten: 2 offen · Lesen, Laufen"), null wenn heute nichts offen ist.</summary>
    public static string? DigestLine(IEnumerable<HabitStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        var open = statuses.Where(s => s.IsOpenToday).ToList();
        if (open.Count == 0)
        {
            return null;
        }

        var names = string.Join(", ", open.Take(3).Select(s => s.Habit.Name.Length > 30 ? s.Habit.Name[..29] + "…" : s.Habit.Name));
        var more = open.Count > 3 ? $" +{open.Count - 3}" : string.Empty;
        return $"Gewohnheiten: {open.Count} offen · {names}{more}";
    }

    /// <summary>Ergebnis jeder aktiven Gewohnheit in der Woche ab <paramref name="weekStart"/> (Montag).</summary>
    public static IReadOnlyList<HabitWeekResult> Week(IEnumerable<Habit> habits, IEnumerable<HabitCheck> checks, DateOnly weekStart)
    {
        ArgumentNullException.ThrowIfNull(habits);
        ArgumentNullException.ThrowIfNull(checks);
        var end = weekStart.AddDays(7);
        var counts = checks.Where(c => c.Date >= weekStart && c.Date < end).GroupBy(c => c.HabitId).ToDictionary(g => g.Key, g => g.Select(c => c.Date).Distinct().Count());
        return [.. Ordered(habits.Where(h => !h.IsArchived)).Select(h => new HabitWeekResult(h, counts.GetValueOrDefault(h.Id), h.WeeklyGoal))];
    }

    /// <summary>"2 von 3 erreicht", null ohne Gewohnheiten.</summary>
    public static string? WeekLine(IReadOnlyList<HabitWeekResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return results.Count == 0 ? null : $"{results.Count(r => r.GoalMet)} von {results.Count} erreicht";
    }

    /// <summary>
    /// Verschiebt eine Gewohnheit um <paramref name="delta"/> Plätze (−1 = nach oben) und nummeriert alle neu (0, 1, 2 …).
    /// Liefert nur die Gewohnheiten, deren Reihenfolge sich geändert hat.
    /// </summary>
    public static IReadOnlyList<Habit> Move(IEnumerable<Habit> habits, string id, int delta)
    {
        ArgumentNullException.ThrowIfNull(habits);
        var list = Ordered(habits).ToList();
        var index = list.FindIndex(h => h.Id == id);
        if (index < 0)
        {
            return [];
        }

        var target = Math.Clamp(index + delta, 0, list.Count - 1);
        var moved = list[index];
        list.RemoveAt(index);
        list.Insert(target, moved);
        return [.. list.Select((h, i) => (Old: h, New: h with { SortOrder = i })).Where(x => x.Old.SortOrder != x.New.SortOrder).Select(x => x.New)];
    }

    /// <summary>Nächster freier Platz am Ende der Liste.</summary>
    public static int NextSortOrder(IEnumerable<Habit> habits)
    {
        ArgumentNullException.ThrowIfNull(habits);
        return habits.Select(h => h.SortOrder + 1).DefaultIfEmpty(0).Max();
    }

    private static IOrderedEnumerable<Habit> Ordered(IEnumerable<Habit> habits) => habits.OrderBy(h => h.SortOrder).ThenBy(h => h.CreatedUtc);
}

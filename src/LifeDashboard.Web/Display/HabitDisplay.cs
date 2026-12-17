using System.Globalization;
using LifeDashboard.Core.Habits;

namespace LifeDashboard.Web.Display;

/// <summary>Kurztexte für Gewohnheiten (Name mit Emoji, Wochentag der Punktreihe, Meta-Zeile).</summary>
public static class HabitDisplay
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    /// <summary>"📚 Lesen" bzw. "Lesen" ohne Emoji.</summary>
    public static string Name(Habit habit)
    {
        ArgumentNullException.ThrowIfNull(habit);
        return habit.Emoji is { } emoji ? $"{emoji} {habit.Name}" : habit.Name;
    }

    /// <summary>Kurzer Wochentag ("Mo", "Di" …) für die Punktreihe.</summary>
    public static string DayLetter(DateOnly date) => date.ToString("ddd", De)[..2];

    /// <summary>"Mo 14.12." für Tooltips.</summary>
    public static string DayLabel(DateOnly date) => date.ToString("ddd d.M.", De).Replace("..", ".", StringComparison.Ordinal);

    /// <summary>"3/4 diese Woche" bzw. bei täglich nur die Serie; leere Teile fallen weg.</summary>
    public static string Meta(HabitStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var parts = new List<string> { status.Habit.TargetText };
        if (status.Habit.Frequency == HabitFrequency.Weekly)
        {
            parts.Add($"{status.ThisWeek.Count}/{status.ThisWeek.Goal} diese Woche{(status.ThisWeek.GoalMet ? " ✓" : string.Empty)}");
        }

        if (status.Streak > 0)
        {
            parts.Add($"🔥 {status.StreakText}");
        }

        return string.Join(" · ", parts);
    }
}

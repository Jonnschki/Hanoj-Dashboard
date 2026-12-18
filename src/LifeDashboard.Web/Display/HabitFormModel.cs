using LifeDashboard.Core.Habits;

namespace LifeDashboard.Web.Display;

/// <summary>Eingaben im Gewohnheiten-Formular (neu bzw. bearbeiten). Geprüft wird in <see cref="Habit.Create"/> bzw. <see cref="Habit.Edit"/>.</summary>
public sealed class HabitFormModel
{
    public string Name { get; set; } = string.Empty;

    public string? Emoji { get; set; }

    public HabitFrequency Frequency { get; set; } = HabitFrequency.Daily;

    public int TimesPerWeek { get; set; } = 3;

    /// <summary>Formular mit den Werten einer bestehenden Gewohnheit.</summary>
    public static HabitFormModel From(Habit habit)
    {
        ArgumentNullException.ThrowIfNull(habit);
        return new HabitFormModel
        {
            Name = habit.Name,
            Emoji = habit.Emoji,
            Frequency = habit.Frequency,
            TimesPerWeek = habit.Frequency == HabitFrequency.Weekly ? habit.TimesPerWeek : 3,
        };
    }
}

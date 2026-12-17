using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Habits;

/// <summary>Wie oft eine Gewohnheit erledigt werden soll.</summary>
public enum HabitFrequency
{
    /// <summary>Jeden Tag; die Serie zählt Tage in Folge.</summary>
    Daily,

    /// <summary>X-mal pro Woche (Montag bis Sonntag); die Serie zählt Wochen in Folge mit erreichtem Ziel.</summary>
    Weekly,
}

/// <summary>
/// Eine Gewohnheit des Benutzers. Abgehakt wird je lokalem Tag (siehe <see cref="HabitCheck"/>).
/// Archivierte Gewohnheiten behalten ihren Verlauf, erscheinen aber nicht mehr im Alltag.
/// </summary>
public sealed record Habit(string Id, string Name, string? Emoji, HabitFrequency Frequency, int TimesPerWeek, int SortOrder, DateTimeOffset CreatedUtc)
{
    public const int MaxNameLength = 60;

    public const int MaxEmojiLength = 16;

    /// <summary>Archiviert seit (null = aktiv).</summary>
    public DateTimeOffset? ArchivedUtc { get; init; }

    public bool IsArchived => ArchivedUtc is not null;

    /// <summary>Wochenziel: täglich = 7, sonst <see cref="TimesPerWeek"/>.</summary>
    public int WeeklyGoal => Frequency == HabitFrequency.Daily ? 7 : TimesPerWeek;

    /// <summary>"täglich" bzw. "3× pro Woche".</summary>
    public string TargetText => Frequency == HabitFrequency.Daily ? "täglich" : $"{TimesPerWeek}× pro Woche";

    /// <summary>Neue Gewohnheit mit geprüften Werten.</summary>
    public static Result<Habit> Create(string? name, string? emoji, HabitFrequency frequency, int timesPerWeek, int sortOrder, DateTimeOffset nowUtc)
        => Validate(name, emoji, frequency, timesPerWeek) is { } error
            ? Result<Habit>.Failure(error)
            : Result<Habit>.Success(new Habit(Guid.NewGuid().ToString("N"), name!.Trim(), CleanEmoji(emoji), frequency, Times(frequency, timesPerWeek), sortOrder, Guard.Utc(nowUtc, nameof(nowUtc))));

    /// <summary>Neuer Name, neues Emoji bzw. neues Ziel. Der Verlauf bleibt.</summary>
    public Result<Habit> Edit(string? name, string? emoji, HabitFrequency frequency, int timesPerWeek)
        => Validate(name, emoji, frequency, timesPerWeek) is { } error
            ? Result<Habit>.Failure(error)
            : Result<Habit>.Success(this with { Name = name!.Trim(), Emoji = CleanEmoji(emoji), Frequency = frequency, TimesPerWeek = Times(frequency, timesPerWeek) });

    private static int Times(HabitFrequency frequency, int timesPerWeek) => frequency == HabitFrequency.Daily ? 7 : timesPerWeek;

    private static string? CleanEmoji(string? emoji) => string.IsNullOrWhiteSpace(emoji) ? null : emoji.Trim();

    private static Error? Validate(string? name, string? emoji, HabitFrequency frequency, int timesPerWeek)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new Error("habit.name", "Bitte einen Namen eingeben.");
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return new Error("habit.name", $"Der Name darf höchstens {MaxNameLength} Zeichen haben.");
        }

        if (emoji is not null && emoji.Trim().Length > MaxEmojiLength)
        {
            return new Error("habit.emoji", "Bitte nur ein Emoji eingeben.");
        }

        if (!Enum.IsDefined(frequency))
        {
            return new Error("habit.target", "Unbekanntes Ziel.");
        }

        return frequency == HabitFrequency.Weekly && timesPerWeek is < 1 or > 7
            ? new Error("habit.target", "Das Wochenziel muss zwischen 1 und 7 liegen.")
            : null;
    }
}

/// <summary>Eine Gewohnheit wurde an einem lokalen Tag erledigt.</summary>
public sealed record HabitCheck(string HabitId, DateOnly Date);

using System.Globalization;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.Sport;

/// <summary>Stand der aktuellen Woche (Montag bis Sonntag) und Serie.</summary>
/// <param name="WeekStart">Montag der Woche.</param>
/// <param name="Sessions">Einheiten in dieser Woche.</param>
/// <param name="Goal">Wochenziel.</param>
/// <param name="StreakWeeks">Wochen in Folge mit erreichtem Ziel (die laufende zählt mit, sobald das Ziel erreicht ist).</param>
public sealed record WeekProgress(DateOnly WeekStart, int Sessions, int Goal, int StreakWeeks)
{
    public bool GoalMet => Sessions >= Goal;
}

/// <summary>Ausdauer je Sportart in einem Zeitraum.</summary>
public sealed record EnduranceSummary(string SportType, string Label, int Count, double DistanceKm, TimeSpan MovingTime, double ElevationMeters)
{
    /// <summary>Pace in min/km (Laufen, Gehen, Wandern), sonst null.</summary>
    public TimeSpan? Pace => SportAnalysis.IsPaceSport(SportType) && DistanceKm > 0.1 ? MovingTime / DistanceKm : null;

    /// <summary>Durchschnitt in km/h (Rad u. a.).</summary>
    public double? SpeedKmh => !SportAnalysis.IsPaceSport(SportType) && MovingTime > TimeSpan.Zero && DistanceKm > 0.1 ? DistanceKm / MovingTime.TotalHours : null;
}

/// <summary>Krafttraining einer Woche.</summary>
public sealed record WeeklyVolume(DateOnly WeekStart, int Sessions, int WorkingSets, double VolumeKg);

/// <summary>Kilometer und Bewegungszeit einer Woche (alle Einheiten).</summary>
public sealed record WeeklyDistance(DateOnly WeekStart, int Sessions, double DistanceKm, TimeSpan MovingTime);

/// <summary>Stand der optionalen Wochenziele für Kilometer und Zeit (Ziel 0 = aus).</summary>
public sealed record WeekTargets(double DistanceKm, int KmGoal, TimeSpan MovingTime, int MinutesGoal)
{
    public bool HasKmGoal => KmGoal > 0;

    public bool HasMinutesGoal => MinutesGoal > 0;

    public int KmPercent => HasKmGoal ? (int)Math.Min(100, DistanceKm * 100 / KmGoal) : 0;

    public int MinutesPercent => HasMinutesGoal ? (int)Math.Min(100, MovingTime.TotalMinutes * 100 / MinutesGoal) : 0;
}

/// <summary>Bester Satz einer Übung in einer Einheit (für den Verlauf).</summary>
public sealed record ExercisePoint(DateTimeOffset StartUtc, double EstimatedOneRepMax, double WeightKg, int Reps);

/// <summary>Bestwert einer Übung (nach geschätztem 1RM).</summary>
public sealed record PersonalRecord(string Exercise, double WeightKg, int Reps, double EstimatedOneRepMax, DateTimeOffset AchievedUtc, string ActivityId);

/// <summary>Auswertungen für Sport-Seite und Digest. Wochen beginnen am Montag (lokale Zeit).</summary>
public static class SportAnalysis
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    public static bool IsPaceSport(string sportType) => sportType is "Run" or "TrailRun" or "VirtualRun" or "Walk" or "Hike";

    /// <summary>Deutscher Name der Sportart.</summary>
    public static string Label(string sportType) => sportType switch
    {
        "Run" => "Laufen",
        "TrailRun" => "Traillauf",
        "VirtualRun" => "Laufband",
        "Ride" => "Rad",
        "GravelRide" => "Gravel",
        "MountainBikeRide" => "Mountainbike",
        "EBikeRide" => "E-Bike",
        "VirtualRide" => "Rad (indoor)",
        "Swim" => "Schwimmen",
        "Walk" => "Gehen",
        "Hike" => "Wandern",
        "WeightTraining" => "Krafttraining",
        "Crossfit" => "Crossfit",
        "Yoga" => "Yoga",
        "Rowing" => "Rudern",
        "AlpineSki" => "Ski alpin",
        "BackcountrySki" => "Skitour",
        "NordicSki" => "Langlauf",
        "Workout" => "Workout",
        _ => sportType,
    };

    /// <summary>Montag der Woche, in der <paramref name="utc"/> (lokal) liegt.</summary>
    public static DateOnly WeekStart(DateTimeOffset utc, TimeZoneInfo zone)
    {
        var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);
        var offset = ((int)local.DayOfWeek + 6) % 7; // Montag = 0
        return local.AddDays(-offset);
    }

    /// <summary>Einheiten diese Woche und Serie erreichter Wochenziele.</summary>
    public static WeekProgress Week(IEnumerable<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int goal)
    {
        goal = Math.Clamp(goal, 1, 14);
        var perWeek = activities.GroupBy(a => WeekStart(a.StartUtc, zone)).ToDictionary(g => g.Key, g => g.Count());
        var current = WeekStart(nowUtc, zone);
        var sessions = perWeek.GetValueOrDefault(current);

        var streak = sessions >= goal ? 1 : 0;
        for (var week = current.AddDays(-7); perWeek.GetValueOrDefault(week) >= goal; week = week.AddDays(-7))
        {
            streak++;
        }

        return new WeekProgress(current, sessions, goal, streak);
    }

    /// <summary>Ausdauer (alles außer Krafttraining) seit <paramref name="fromUtc"/>, häufigste Sportart zuerst.</summary>
    public static IReadOnlyList<EnduranceSummary> Endurance(IEnumerable<SportActivity> activities, DateTimeOffset fromUtc)
        => activities
            .Where(a => a.StartUtc >= fromUtc && !a.IsStrength && a.DistanceMeters > 0)
            .GroupBy(a => a.SportType, StringComparer.Ordinal)
            .Select(g => new EnduranceSummary(
                g.Key,
                Label(g.Key),
                g.Count(),
                g.Sum(a => a.DistanceMeters) / 1000d,
                TimeSpan.FromTicks(g.Sum(a => a.MovingTime.Ticks)),
                g.Sum(a => a.ElevationGainMeters ?? 0)))
            .OrderByDescending(s => s.Count)
            .ThenByDescending(s => s.DistanceKm)
            .ToList();

    /// <summary>Krafttraining der letzten <paramref name="weeks"/> Wochen (älteste zuerst, leere Wochen mit 0).</summary>
    public static IReadOnlyList<WeeklyVolume> StrengthVolume(IEnumerable<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int weeks = 8)
    {
        var current = WeekStart(nowUtc, zone);
        var byWeek = activities
            .Where(a => a.IsStrength)
            .GroupBy(a => WeekStart(a.StartUtc, zone))
            .ToDictionary(g => g.Key, g => g.Select(a => HevyDescriptionParser.Parse(a.Description)).ToList());

        return Enumerable.Range(0, weeks)
            .Select(i => current.AddDays(-7 * (weeks - 1 - i)))
            .Select(week => byWeek.TryGetValue(week, out var list)
                ? new WeeklyVolume(week, list.Count, list.Sum(w => w?.WorkingSets ?? 0), list.Sum(w => w?.VolumeKg ?? 0))
                : new WeeklyVolume(week, 0, 0, 0))
            .ToList();
    }

    /// <summary>Bestwert je Übung (höchstes geschätztes 1RM), zuletzt erreichte zuerst.</summary>
    public static IReadOnlyList<PersonalRecord> PersonalRecords(IEnumerable<SportActivity> activities)
    {
        var best = new Dictionary<string, PersonalRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var activity in activities.Where(a => a.IsStrength).OrderBy(a => a.StartUtc))
        {
            foreach (var exercise in HevyDescriptionParser.Parse(activity.Description)?.Exercises ?? [])
            {
                if (exercise.BestSet is not { EstimatedOneRepMax: { } e1rm } set)
                {
                    continue;
                }

                if (!best.TryGetValue(exercise.Name, out var current) || e1rm > current.EstimatedOneRepMax + 0.01)
                {
                    best[exercise.Name] = new PersonalRecord(exercise.Name, set.WeightKg!.Value, set.Reps!.Value, Math.Round(e1rm, 1), activity.StartUtc, activity.Id);
                }
            }
        }

        return best.Values.OrderByDescending(p => p.AchievedUtc).ThenBy(p => p.Exercise, StringComparer.Ordinal).ToList();
    }

    /// <summary>Kilometer und Zeit dieser Woche gegen die optionalen Ziele.</summary>
    public static WeekTargets Targets(IEnumerable<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int kmGoal, int minutesGoal)
    {
        var current = WeekStart(nowUtc, zone);
        var week = activities.Where(a => WeekStart(a.StartUtc, zone) == current).ToList();
        return new WeekTargets(
            week.Sum(a => a.DistanceMeters) / 1000d,
            Math.Clamp(kmGoal, 0, 1000),
            TimeSpan.FromTicks(week.Sum(a => a.MovingTime.Ticks)),
            Math.Clamp(minutesGoal, 0, 6000));
    }

    /// <summary>Kilometer und Zeit je Woche der letzten <paramref name="weeks"/> Wochen (älteste zuerst, leere Wochen mit 0).</summary>
    public static IReadOnlyList<WeeklyDistance> Distance(IEnumerable<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int weeks = 12)
    {
        var current = WeekStart(nowUtc, zone);
        var byWeek = activities.GroupBy(a => WeekStart(a.StartUtc, zone)).ToDictionary(g => g.Key, g => g.ToList());
        return Enumerable.Range(0, weeks)
            .Select(i => current.AddDays(-7 * (weeks - 1 - i)))
            .Select(week => byWeek.TryGetValue(week, out var list)
                ? new WeeklyDistance(week, list.Count, list.Sum(a => a.DistanceMeters) / 1000d, TimeSpan.FromTicks(list.Sum(a => a.MovingTime.Ticks)))
                : new WeeklyDistance(week, 0, 0, TimeSpan.Zero))
            .ToList();
    }

    /// <summary>Längste Serie von Wochen in Folge mit erreichtem Einheiten-Ziel (laufende Woche zählt erst, wenn erreicht).</summary>
    public static int BestStreakWeeks(IEnumerable<SportActivity> activities, TimeZoneInfo zone, int goal)
    {
        goal = Math.Clamp(goal, 1, 14);
        var met = activities.GroupBy(a => WeekStart(a.StartUtc, zone)).Where(g => g.Count() >= goal).Select(g => g.Key).Order().ToList();
        int best = 0, run = 0;
        DateOnly? previous = null;
        foreach (var week in met)
        {
            run = previous is { } p && p.AddDays(7) == week ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = week;
        }

        return best;
    }

    /// <summary>Übungen aus den Krafttrainings, häufigste zuerst (für die Auswahl im Verlauf).</summary>
    public static IReadOnlyList<string> ExerciseNames(IEnumerable<SportActivity> activities)
        => activities
            .Where(a => a.IsStrength)
            .SelectMany(a => HevyDescriptionParser.Parse(a.Description)?.Exercises ?? [])
            .Where(e => e.BestSet is { EstimatedOneRepMax: not null })
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.First().Name)
            .ToList();

    /// <summary>Bester Satz (geschätztes 1RM) je Einheit für eine Übung, älteste zuerst.</summary>
    public static IReadOnlyList<ExercisePoint> ExerciseHistory(IEnumerable<SportActivity> activities, string exercise)
        => activities
            .Where(a => a.IsStrength)
            .OrderBy(a => a.StartUtc)
            .Select(a => (a.StartUtc, Log: HevyDescriptionParser.Parse(a.Description)?.Exercises
                .FirstOrDefault(e => string.Equals(e.Name, exercise, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Log?.BestSet is { EstimatedOneRepMax: not null, WeightKg: not null, Reps: not null })
            .Select(x => new ExercisePoint(x.StartUtc, Math.Round(x.Log!.BestSet!.EstimatedOneRepMax!.Value, 1), x.Log.BestSet.WeightKg!.Value, x.Log.BestSet.Reps!.Value))
            .ToList();

    /// <summary>Kurze Zeile für den Digest, z. B. "Sport: 2/3 diese Woche · 12/20 km · Serie 4 Wo. · zuletzt Krafttraining gestern".</summary>
    public static string? DigestLine(IReadOnlyCollection<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int goal, int kmGoal = 0, int minutesGoal = 0)
    {
        if (activities.Count == 0)
        {
            return null;
        }

        var week = Week(activities, nowUtc, zone, goal);
        var text = $"Sport: {week.Sessions}/{week.Goal} diese Woche";
        var targets = Targets(activities, nowUtc, zone, kmGoal, minutesGoal);
        if (targets.HasKmGoal)
        {
            text += $" · {targets.DistanceKm.ToString("0", De)}/{targets.KmGoal} km";
        }

        if (targets.HasMinutesGoal)
        {
            text += $" · {(int)targets.MovingTime.TotalMinutes}/{targets.MinutesGoal} min";
        }
        if (week.StreakWeeks > 0)
        {
            text += $" · Serie {week.StreakWeeks} Wo.";
        }

        var last = activities.MaxBy(a => a.StartUtc)!;
        var days = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime).DayNumber
            - DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(last.StartUtc, zone).DateTime).DayNumber;
        var when = days switch
        {
            0 => "heute",
            1 => "gestern",
            _ => $"vor {days} Tagen",
        };
        var detail = last.IsStrength && HevyDescriptionParser.Parse(last.Description) is { VolumeKg: > 0 } workout
            ? $" ({workout.VolumeKg.ToString("#,0", De)} kg)"
            : last.DistanceMeters > 0 ? $" ({(last.DistanceMeters / 1000d).ToString("0.0", De)} km)" : string.Empty;
        return $"{text} · zuletzt {Label(last.SportType)}{detail} {when}";
    }
}

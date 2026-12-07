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

    /// <summary>Kurze Zeile für den Digest, z. B. "Sport: 2/3 diese Woche · Serie 4 Wo. · zuletzt Krafttraining gestern".</summary>
    public static string? DigestLine(IReadOnlyCollection<SportActivity> activities, DateTimeOffset nowUtc, TimeZoneInfo zone, int goal)
    {
        if (activities.Count == 0)
        {
            return null;
        }

        var week = Week(activities, nowUtc, zone, goal);
        var text = $"Sport: {week.Sessions}/{week.Goal} diese Woche";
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

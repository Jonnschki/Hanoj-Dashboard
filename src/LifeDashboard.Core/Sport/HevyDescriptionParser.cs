using System.Globalization;
using System.Text.RegularExpressions;

namespace LifeDashboard.Core.Sport;

/// <summary>Ein Satz einer Übung.</summary>
/// <param name="WeightKg">Gewicht in kg (lbs werden umgerechnet), null bei Körpergewicht.</param>
/// <param name="Reps">Wiederholungen, null bei Zeit-Sätzen.</param>
/// <param name="Duration">Dauer bei Zeit-Sätzen (z. B. Plank).</param>
/// <param name="IsWarmup">Aufwärmsatz (zählt nicht zu Volumen und Bestwerten).</param>
public sealed record SetLog(double? WeightKg, int? Reps, TimeSpan? Duration, bool IsWarmup)
{
    /// <summary>Volumen (kg × Wiederholungen) ohne Aufwärmsätze.</summary>
    public double VolumeKg => IsWarmup || WeightKg is null || Reps is null ? 0 : WeightKg.Value * Reps.Value;

    /// <summary>Geschätztes 1-Wiederholungs-Maximum (Epley), nur für 1–12 Wiederholungen mit Gewicht.</summary>
    public double? EstimatedOneRepMax => IsWarmup || WeightKg is not > 0 || Reps is not (>= 1 and <= 12)
        ? null
        : Reps == 1 ? WeightKg : WeightKg * (1 + (Reps.Value / 30d));
}

/// <summary>Eine Übung mit ihren Sätzen.</summary>
public sealed record ExerciseLog(string Name, IReadOnlyList<SetLog> Sets)
{
    public int WorkingSets => Sets.Count(s => !s.IsWarmup);

    public double VolumeKg => Sets.Sum(s => s.VolumeKg);

    /// <summary>Bester Satz nach geschätztem 1RM (null, wenn kein Satz mit Gewicht).</summary>
    public SetLog? BestSet => Sets.Where(s => s.EstimatedOneRepMax is not null).MaxBy(s => s.EstimatedOneRepMax);
}

/// <summary>Krafttraining, aus der Beschreibung gelesen.</summary>
public sealed record StrengthWorkout(IReadOnlyList<ExerciseLog> Exercises)
{
    public int WorkingSets => Exercises.Sum(e => e.WorkingSets);

    public int Reps => Exercises.Sum(e => e.Sets.Where(s => !s.IsWarmup).Sum(s => s.Reps ?? 0));

    public double VolumeKg => Exercises.Sum(e => e.VolumeKg);
}

/// <summary>
/// Liest Übungen und Sätze aus der Beschreibung, die Hevy (oder ähnliche Apps) zu Strava schreibt, z. B.:
/// <code>
/// Bench Press (Barbell)
/// Set 1: 60 kg x 10
/// Set 2: 80 kg x 8 [Failure]
///
/// Pull Up
/// Set 1: 12 reps
/// </code>
/// Bewusst tolerant (Deutsch/Englisch, kg/lbs, "W" für Aufwärmsätze, Zeit-Sätze). Unbekannte Zeilen werden übersprungen.
/// Erkennt der Parser keine Sätze, liefert er null; die Oberfläche zeigt dann den Originaltext.
/// </summary>
public static partial class HevyDescriptionParser
{
    private const double KgPerLb = 0.45359237;

    [GeneratedRegex(@"^\s*[-•*]?\s*(?:(?:set|satz|serie)\s*)?(?<idx>\d{1,2}|w|wu|warm-?up|aufwärm\w*|d|f)\s*[:.)\-–]\s*(?<rest>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SetPrefix();

    [GeneratedRegex(@"^\s*[-•*]?\s*(?<rest>\d+(?:[.,]\d+)?\s*(?:kg|lbs?)\s*[x×*]\s*\d+.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareSet();

    [GeneratedRegex(@"(?<w>\d+(?:[.,]\d+)?)\s*(?<u>kg|lbs?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Weight();

    [GeneratedRegex(@"[x×*]\s*(?<r>\d{1,3})\b|\b(?<r>\d{1,3})\s*(?:reps?|wdh\.?|wiederholungen)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RepCount();

    [GeneratedRegex(@"\b(?:(?<h>\d+)\s*h\s*)?(?:(?<m>\d+)\s*min\s*)?(?:(?<s>\d+)\s*(?:s|sec|sek)\b)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(@"\b(?<m>\d{1,2}):(?<s>\d{2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex ClockDuration();

    public static StrengthWorkout? Parse(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var exercises = new List<ExerciseLog>();
        string? name = null;
        var sets = new List<SetLog>();

        void Flush()
        {
            if (name is not null && sets.Count > 0)
            {
                exercises.Add(new ExerciseLog(name, sets.ToList()));
            }

            name = null;
            sets.Clear();
        }

        foreach (var raw in description.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || IsFooter(line))
            {
                continue;
            }

            var prefixed = SetPrefix().Match(line);
            var bare = prefixed.Success ? null : BareSet().Match(line);
            if (name is not null && (prefixed.Success || bare!.Success))
            {
                var idx = prefixed.Success ? prefixed.Groups["idx"].Value : string.Empty;
                var rest = prefixed.Success ? prefixed.Groups["rest"].Value : bare!.Groups["rest"].Value;
                if (ParseSet(rest, IsWarmupMarker(idx)) is { } set)
                {
                    sets.Add(set);
                    continue;
                }
            }

            // Kein Satz: neue Übung (Name), sofern die Zeile danach aussieht. Notizen ohne Sätze fallen beim Flush weg.
            if (line.Length <= 80 && line.Any(char.IsLetter))
            {
                Flush();
                name = line;
            }
        }

        Flush();
        return exercises.Count > 0 ? new StrengthWorkout(exercises) : null;
    }

    private static bool IsWarmupMarker(string idx)
        => idx.Equals("w", StringComparison.OrdinalIgnoreCase)
        || idx.Equals("wu", StringComparison.OrdinalIgnoreCase)
        || idx.StartsWith("warm", StringComparison.OrdinalIgnoreCase)
        || idx.StartsWith("aufwärm", StringComparison.OrdinalIgnoreCase);

    private static bool IsFooter(string line)
        => line.Contains("hevy", StringComparison.OrdinalIgnoreCase)
        || line.Contains("http", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith('#');

    private static SetLog? ParseSet(string rest, bool warmup)
    {
        double? weight = null;
        if (Weight().Match(rest) is { Success: true } w)
        {
            var value = double.Parse(w.Groups["w"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            weight = w.Groups["u"].Value.StartsWith("lb", StringComparison.OrdinalIgnoreCase) ? Math.Round(value * KgPerLb, 1) : value;
        }

        int? reps = RepCount().Match(rest) is { Success: true } r ? int.Parse(r.Groups["r"].Value, CultureInfo.InvariantCulture) : null;

        TimeSpan? duration = null;
        if (reps is null)
        {
            if (ClockDuration().Match(rest) is { Success: true } c)
            {
                duration = new TimeSpan(0, int.Parse(c.Groups["m"].Value, CultureInfo.InvariantCulture), int.Parse(c.Groups["s"].Value, CultureInfo.InvariantCulture));
            }
            else
            {
                foreach (Match d in Duration().Matches(rest))
                {
                    if (d.Length > 0 && (d.Groups["h"].Success || d.Groups["m"].Success || d.Groups["s"].Success))
                    {
                        duration = new TimeSpan(Num(d, "h"), Num(d, "m"), Num(d, "s"));
                        break;
                    }
                }
            }
        }

        warmup |= rest.Contains("warm", StringComparison.OrdinalIgnoreCase) || rest.Contains("aufwärm", StringComparison.OrdinalIgnoreCase);
        return weight is null && reps is null && duration is null ? null : new SetLog(weight, reps, duration, warmup);
    }

    private static int Num(Match m, string group) => m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
}

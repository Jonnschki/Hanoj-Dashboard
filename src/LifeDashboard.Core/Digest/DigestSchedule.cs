namespace LifeDashboard.Core.Digest;

/// <summary>
/// Was an einem Tag schon verschickt wurde: Zeitpunkte und Links der Schlagzeilen
/// (damit der Digest am Nachmittag nicht dieselben Meldungen wie am Morgen bringt).
/// </summary>
public sealed record DigestDayState(DateOnly Date, IReadOnlyList<TimeOnly> SentSlots, IReadOnlyList<string> SentLinks)
{
    /// <summary>Höchstens so viele Links merken (reicht für mehrere Digests am Tag).</summary>
    public const int MaxLinks = 200;

    public static DigestDayState Empty(DateOnly date) => new(date, [], []);

    /// <summary>Stand für <paramref name="today"/>: ein Stand von gestern zählt nicht mehr.</summary>
    public DigestDayState For(DateOnly today) => Date == today ? this : Empty(today);

    /// <summary>Markiert alle Zeitpunkte bis <paramref name="now"/> als erledigt und merkt sich die Links.</summary>
    public DigestDayState MarkSent(IReadOnlyList<TimeOnly> times, TimeOnly now, IEnumerable<string> links) => this with
    {
        SentSlots = SentSlots.Concat(times.Where(t => t <= now)).Distinct().Order().ToList(),
        SentLinks = SentLinks.Concat(links).Distinct(StringComparer.Ordinal).TakeLast(MaxLinks).ToList(),
    };
}

/// <summary>Entscheidet, wann ein Digest fällig ist (läuft im Web jede Minute).</summary>
public static class DigestSchedule
{
    /// <summary>
    /// So lange nach dem Zeitpunkt wird ein verpasster Digest noch geschickt (z. B. nach einem Neustart des Servers).
    /// Ältere Zeitpunkte entfallen, statt Stunden später zu kommen.
    /// </summary>
    public static readonly TimeSpan CatchUpWindow = TimeSpan.FromMinutes(45);

    /// <summary>
    /// Der späteste fällige, heute noch nicht verschickte Zeitpunkt, sonst null.
    /// Sind mehrere fällig (z. B. 06:30 und 06:45 nach einem Neustart um 06:50), kommt nur ein Digest.
    /// </summary>
    public static TimeOnly? DueSlot(IReadOnlyList<TimeOnly> times, TimeOnly now, DigestDayState today)
    {
        TimeOnly? due = null;
        foreach (var time in times)
        {
            if (time <= now && now - time <= CatchUpWindow && !today.SentSlots.Contains(time) && (due is null || time > due))
            {
                due = time;
            }
        }

        return due;
    }
}

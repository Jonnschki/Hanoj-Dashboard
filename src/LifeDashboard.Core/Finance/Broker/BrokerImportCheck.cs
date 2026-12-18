namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Ergebnis des Abgleichs: was neu ist und was schon erfasst war.</summary>
public sealed record BrokerImportCheck(IReadOnlyList<BrokerTransaction> New, IReadOnlyList<BrokerTransaction> AlreadyKnown)
{
    /// <summary>Zeitraum der Datei (null bei leerer Datei).</summary>
    public (DateTimeOffset From, DateTimeOffset To)? Range { get; init; }

    /// <summary>
    /// Vergleicht die Buchungen einer Datei mit den bereits gespeicherten Schlüsseln. Ein späterer Export mit
    /// überlappendem Zeitraum liefert so nur die wirklich neuen Buchungen.
    /// </summary>
    public static BrokerImportCheck Compare(IReadOnlyCollection<BrokerTransaction> file, IReadOnlySet<string> knownKeys)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(knownKeys);
        var fresh = file.Where(t => !knownKeys.Contains(t.Key)).ToList();
        var known = file.Where(t => knownKeys.Contains(t.Key)).ToList();
        return new BrokerImportCheck(fresh, known)
        {
            Range = file.Count == 0 ? null : (file.Min(t => t.TimeUtc), file.Max(t => t.TimeUtc)),
        };
    }
}

using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.Sync;

/// <summary>Parameter eines Sync-Laufs.</summary>
public sealed record SyncRequest
{
    /// <summary>IDs der EIGENEN Kalender, die untereinander gespiegelt werden. Fremde Kalender werden ignoriert.</summary>
    public required IReadOnlyCollection<string> MirrorCalendarIds { get; init; }

    /// <summary>Zeitfenster für Termine.</summary>
    public required DateRange Window { get; init; }

    /// <summary>Nur planen, nichts schreiben.</summary>
    public bool DryRun { get; init; } = true;

    /// <summary>Löschungen ausführen? Default false: Löschungen erscheinen nur im Report und warten auf Bestätigung.</summary>
    public bool ConfirmDeletes { get; init; }

    /// <summary>
    /// Einzeln bestätigte Löschungen (z. B. aus dem Dry-Run-Report). Nur diese werden gelöscht, alle anderen bleiben
    /// vorgemerkt. Eine Bestätigung wirkt nur, wenn die Engine die Löschung in diesem Lauf selbst wieder plant
    /// (Ledger kennt die Spiegelung, Original fehlt weiterhin).
    /// </summary>
    public IReadOnlyCollection<DeleteConfirmation> ConfirmedDeletes { get; init; } = [];

    /// <summary>Zielkalender für Sportaktivitäten (null = kein Import).</summary>
    public string? ActivityTargetCalendarId { get; init; }

    /// <summary>Aktivitäten ab diesem Zeitpunkt importieren.</summary>
    public DateTimeOffset? ActivitiesSinceUtc { get; init; }

    /// <summary>Spiegelungsregeln für diesen Lauf (z. B. aus den Nutzereinstellungen). Null = Regeln der Engine.</summary>
    public SyncRules? Rules { get; init; }
}

/// <summary>Bestätigung einer einzelnen Löschung: welche Spiegelung (Original-Schlüssel) in welchem Zielkalender.</summary>
public sealed record DeleteConfirmation(string OriginKey, string TargetCalendarId)
{
    /// <summary>Bestätigung passend zu einer vorgemerkten Löschung aus dem Report.</summary>
    public static DeleteConfirmation For(SyncAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new DeleteConfirmation(action.OriginKey, action.Target.Id);
    }
}

/// <summary>Fortschritt für die UI.</summary>
public sealed record SyncProgress(double Fraction, string Message);

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>
/// Schema-Migrationen der SQLite-Datenbank.
/// Regeln: Migrationen laufen nur vorwärts. Bestehende Einträge NIE ändern, neue nur hinten anhängen.
/// Index + 1 = Zielversion. Jede Migration ist eine Liste einzelner SQL-Anweisungen
/// (sqlite-net führt pro Aufruf nur eine Anweisung aus).
/// Zeitpunkte werden als UTC-Ticks (INTEGER) gespeichert.
/// </summary>
public static class DatabaseSchema
{
    public static readonly IReadOnlyList<string[]> Migrations =
    [
        // Version 1: Ledger, Sync-Historie, Einstellungen
        [
            """
            CREATE TABLE Ledger (
                OriginKey             TEXT    NOT NULL,
                TargetCalendarId      TEXT    NOT NULL,
                OriginProvider        TEXT    NOT NULL,
                SourceCalendarId      TEXT    NULL,
                OriginNativeId        TEXT    NOT NULL,
                OriginStartUtcTicks   INTEGER NOT NULL,
                TargetEventId         TEXT    NOT NULL,
                SyncHash              TEXT    NOT NULL,
                TargetLastModifiedUtcTicks INTEGER NOT NULL,
                LastSyncedUtcTicks    INTEGER NOT NULL,
                Status                TEXT    NOT NULL,
                PRIMARY KEY (OriginKey, TargetCalendarId)
            )
            """,
            "CREATE INDEX IX_Ledger_Target ON Ledger (TargetCalendarId, TargetEventId)",
            "CREATE INDEX IX_Ledger_Source ON Ledger (SourceCalendarId)",
            """
            CREATE TABLE SyncRun (
                Id                 TEXT    PRIMARY KEY,
                StartedUtcTicks    INTEGER NOT NULL,
                FinishedUtcTicks   INTEGER NULL,
                DryRun             INTEGER NOT NULL,
                Status             TEXT    NOT NULL,
                Created            INTEGER NOT NULL,
                Updated            INTEGER NOT NULL,
                Deleted            INTEGER NOT NULL,
                Conflicts          INTEGER NOT NULL,
                Errors             INTEGER NOT NULL
            )
            """,
            "CREATE INDEX IX_SyncRun_Started ON SyncRun (StartedUtcTicks DESC)",
            """
            CREATE TABLE Setting (
                Key   TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            )
            """,
        ],

        // Version 2: lokaler Speicher der Sportaktivitäten (Strava), damit Auswertungen ohne API-Anfragen laufen.
        // Json = SportActivity; DetailsLoaded = Beschreibung (Hevy-Sätze) schon per Detailabfrage geholt.
        [
            """
            CREATE TABLE Activity (
                Id             TEXT    NOT NULL,
                Provider       TEXT    NOT NULL,
                StartUtcTicks  INTEGER NOT NULL,
                SportType      TEXT    NOT NULL,
                DetailsLoaded  INTEGER NOT NULL,
                Json           TEXT    NOT NULL,
                PRIMARY KEY (Provider, Id)
            )
            """,
            "CREATE INDEX IX_Activity_Start ON Activity (StartUtcTicks DESC)",
        ],

        // Version 3: Aufgaben (To-dos). DueDate "yyyy-MM-dd", DueTime "HH:mm" (lokal), beide optional.
        [
            """
            CREATE TABLE Todo (
                Id               TEXT    PRIMARY KEY,
                Title            TEXT    NOT NULL,
                DueDate          TEXT    NULL,
                DueTime          TEXT    NULL,
                CreatedUtcTicks  INTEGER NOT NULL,
                DoneUtcTicks     INTEGER NULL,
                ReminderSent     INTEGER NOT NULL
            )
            """,
            "CREATE INDEX IX_Todo_Due ON Todo (DoneUtcTicks, DueDate)",
        ],

        // Version 4: Finanzen. Depot-Positionen und Bankbuchungen (Beträge als Text, damit decimal exakt bleibt).
        [
            """
            CREATE TABLE Holding (
                Id               TEXT    PRIMARY KEY,
                Symbol           TEXT    NOT NULL,
                Name             TEXT    NULL,
                Quantity         TEXT    NOT NULL,
                BuyPrice         TEXT    NOT NULL,
                CreatedUtcTicks  INTEGER NOT NULL
            )
            """,
            """
            CREATE TABLE BankTransaction (
                Id        TEXT PRIMARY KEY,
                Date      TEXT NOT NULL,
                Amount    TEXT NOT NULL,
                Text      TEXT NOT NULL,
                Category  TEXT NOT NULL
            )
            """,
            "CREATE INDEX IX_BankTransaction_Date ON BankTransaction (Date)",
        ],

        // Version 5: wiederkehrende Aufgaben. Rhythmus als Text (bestehende Aufgaben "None") und Bezugsdatum der Serie.
        [
            "ALTER TABLE Todo ADD COLUMN Repeat TEXT NOT NULL DEFAULT 'None'",
            "ALTER TABLE Todo ADD COLUMN RepeatAnchor TEXT NULL",
        ],
        // Version 6: Gewohnheiten. Frequency als Text (Daily/Weekly), Häkchen je lokalem Tag (Date "yyyy-MM-dd").
        [
            """
            CREATE TABLE Habit (
                Id                TEXT    PRIMARY KEY,
                Name              TEXT    NOT NULL,
                Emoji             TEXT    NULL,
                Frequency         TEXT    NOT NULL,
                TimesPerWeek      INTEGER NOT NULL,
                SortOrder         INTEGER NOT NULL,
                CreatedUtcTicks   INTEGER NOT NULL,
                ArchivedUtcTicks  INTEGER NULL
            )
            """,
            """
            CREATE TABLE HabitCheck (
                HabitId  TEXT NOT NULL,
                Date     TEXT NOT NULL,
                PRIMARY KEY (HabitId, Date)
            )
            """,
            "CREATE INDEX IX_HabitCheck_Date ON HabitCheck (Date)",
        ],

        // Version 7: Aufgaben-Management. Liste, Wichtigkeit (Text), Notizen und der eingeplante Kalendertermin.
        [
            "ALTER TABLE Todo ADD COLUMN ListName TEXT NULL",
            "ALTER TABLE Todo ADD COLUMN Priority TEXT NOT NULL DEFAULT 'Normal'",
            "ALTER TABLE Todo ADD COLUMN Notes TEXT NULL",
            "ALTER TABLE Todo ADD COLUMN PlanCalendarId TEXT NULL",
            "ALTER TABLE Todo ADD COLUMN PlanEventId TEXT NULL",
            "ALTER TABLE Todo ADD COLUMN PlanStartUtcTicks INTEGER NULL",
            "ALTER TABLE Todo ADD COLUMN PlanMinutes INTEGER NULL",
        ],
    ];

    /// <summary>Aktuelle Zielversion.</summary>
    public static int CurrentVersion => Migrations.Count;
}

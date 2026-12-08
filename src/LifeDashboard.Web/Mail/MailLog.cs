using SQLite;

namespace LifeDashboard.Web.Mail;

/// <summary>Ein Eintrag im Mail-Protokoll: was an wen ging und was der Mailserver geantwortet hat.</summary>
[Table("MailLog")]
public sealed class MailLogEntry
{
    [PrimaryKey]
    [AutoIncrement]
    public long Id { get; set; }

    [Indexed]
    public DateTime SentUtc { get; set; }

    /// <summary>Art der Mail, z. B. Digest, Test, Konto bestätigen.</summary>
    public string Kind { get; set; } = string.Empty;

    public string Recipient { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>Gesendet, Fehlgeschlagen oder Nicht eingerichtet.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Fehlertext inkl. Antwort des Mailservers (z. B. "535 Authentication credentials invalid").</summary>
    public string? Error { get; set; }

    /// <summary>Verwendeter Mailserver (Host:Port) und Absender, ohne Passwort.</summary>
    public string? Server { get; set; }

    [Ignore]
    public bool IsSuccess => Status == MailLog.Sent;
}

/// <summary>
/// Protokoll aller Sendeversuche des E-Mail-Bots in einer eigenen SQLite-Datei (<c>/data/mail-log.db3</c>),
/// für alle Konten gemeinsam. Gespeichert werden Zeit, Art, Empfänger, Betreff, Ergebnis und die Antwort des
/// Mailservers – nie der Inhalt, denn Bestätigungs- und Passwort-Mails enthalten geheime Links.
/// Einträge älter als <see cref="Retention"/> werden beim Schreiben gelöscht.
/// </summary>
public sealed class MailLog(string path) : IAsyncDisposable
{
    public const string Sent = "Gesendet";
    public const string Failed = "Fehlgeschlagen";
    public const string NotConfigured = "Nicht eingerichtet";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    private readonly SemaphoreSlim _init = new(1, 1);
    private SQLiteAsyncConnection? _connection;

    public string Path { get; } = path;

    public async Task AddAsync(MailLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var connection = await ConnectionAsync().ConfigureAwait(false);
        await connection.InsertAsync(entry).ConfigureAwait(false);
        var cutoff = entry.SentUtc - Retention;
        await connection.ExecuteAsync("DELETE FROM MailLog WHERE SentUtc < ?", cutoff).ConfigureAwait(false);
    }

    /// <summary>Neueste Einträge zuerst.</summary>
    public async Task<IReadOnlyList<MailLogEntry>> LatestAsync(int count = 50)
    {
        var connection = await ConnectionAsync().ConfigureAwait(false);
        return await connection.Table<MailLogEntry>().OrderByDescending(e => e.Id).Take(count).ToListAsync().ConfigureAwait(false);
    }

    private async Task<SQLiteAsyncConnection> ConnectionAsync()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        await _init.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is null)
            {
                var connection = new SQLiteAsyncConnection(Path, SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
                await connection.CreateTableAsync<MailLogEntry>().ConfigureAwait(false);
                _connection = connection;
            }

            return _connection;
        }
        finally
        {
            _init.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
        }

        _init.Dispose();
    }
}

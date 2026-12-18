using System.Globalization;
using LifeDashboard.Core.Finance.Broker;

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>Ein Upload eines Broker-Exports (Historie für „was wurde wann erfasst“).</summary>
public sealed record BrokerImportRecord(string Id, string FileName, DateTimeOffset ImportedUtc, int Added, int Skipped, DateTimeOffset? FromUtc, DateTimeOffset? ToUtc);

/// <summary>Buchungen aus Broker-Exporten, Upload-Historie und eigene Angaben je Wertpapier (nur in der Datenbank des Benutzers).</summary>
public sealed class SqliteBrokerStore(SqliteDatabase database)
{
    public async Task<IReadOnlyList<BrokerTransaction>> GetTransactionsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<TransactionRow>("SELECT * FROM BrokerTransaction ORDER BY TimeUtcTicks, rowid").ConfigureAwait(false);
        return [.. rows.Select(ToDomain)];
    }

    public async Task<IReadOnlySet<string>> GetKeysAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var keys = await db.QueryScalarsAsync<string>("SELECT Key FROM BrokerTransaction").ConfigureAwait(false);
        return keys.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Übernimmt nur Buchungen, deren Schlüssel noch unbekannt ist, und merkt sich den Upload. Liefert die Zahl der neuen.</summary>
    public async Task<int> ImportAsync(string fileName, IReadOnlyList<BrokerTransaction> transactions, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var importId = Guid.NewGuid().ToString("N");
        var added = 0;
        await db.RunInTransactionAsync(tx =>
        {
            foreach (var t in transactions)
            {
                added += tx.Execute(
                    """
                    INSERT OR IGNORE INTO BrokerTransaction
                        (Key, TimeUtcTicks, Category, Type, Symbol, Name, AssetClass, Shares, Price, Amount, Fee, Tax, Currency,
                         OriginalAmount, OriginalCurrency, FxRate, Description, ImportId)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    t.Key, t.TimeUtc.UtcTicks, t.Category, t.Type, t.Symbol, t.Name, t.AssetClass, Text(t.Shares), Text(t.Price),
                    Text(t.Amount), Text(t.Fee), Text(t.Tax), t.Currency, Text(t.OriginalAmount), t.OriginalCurrency, Text(t.FxRate),
                    t.Description, importId);
            }

            tx.Execute(
                "INSERT INTO BrokerImport (Id, FileName, ImportedUtcTicks, Added, Skipped, FromUtcTicks, ToUtcTicks) VALUES (?, ?, ?, ?, ?, ?, ?)",
                importId, fileName, nowUtc.UtcTicks, added, transactions.Count - added,
                transactions.Count == 0 ? null : transactions.Min(t => t.TimeUtc).UtcTicks,
                transactions.Count == 0 ? null : transactions.Max(t => t.TimeUtc).UtcTicks);
        }).ConfigureAwait(false);
        return added;
    }

    public async Task<IReadOnlyList<BrokerImportRecord>> GetImportsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<ImportRow>("SELECT * FROM BrokerImport ORDER BY ImportedUtcTicks DESC").ConfigureAwait(false);
        return [.. rows.Select(r => new BrokerImportRecord(r.Id, r.FileName, Utc(r.ImportedUtcTicks), r.Added, r.Skipped, UtcOrNull(r.FromUtcTicks), UtcOrNull(r.ToUtcTicks)))];
    }

    /// <summary>Alle Broker-Daten löschen (Buchungen und Upload-Historie; eigene Angaben je Wertpapier bleiben).</summary>
    public async Task<int> ClearAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var removed = 0;
        await db.RunInTransactionAsync(tx =>
        {
            removed = tx.Execute("DELETE FROM BrokerTransaction");
            tx.Execute("DELETE FROM BrokerImport");
        }).ConfigureAwait(false);
        return removed;
    }

    public async Task<IReadOnlyDictionary<string, InstrumentSettings>> GetInstrumentsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<InstrumentRow>("SELECT * FROM BrokerInstrument").ConfigureAwait(false);
        return rows.ToDictionary(
            r => r.Symbol,
            r => new InstrumentSettings(r.Symbol, Enum.TryParse<InstrumentKind>(r.Kind, out var k) ? k : null, r.Country, r.Currency, r.Ticker),
            StringComparer.Ordinal);
    }

    /// <summary>Speichert eigene Angaben; ganz leere Angaben löschen den Eintrag (zurück zur Erkennung).</summary>
    public async Task SaveInstrumentAsync(InstrumentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        if (settings.Kind is null && Clean(settings.Country) is null && Clean(settings.Currency) is null && Clean(settings.Ticker) is null)
        {
            await db.ExecuteAsync("DELETE FROM BrokerInstrument WHERE Symbol = ?", settings.Symbol).ConfigureAwait(false);
            return;
        }

        await db.ExecuteAsync(
            "INSERT OR REPLACE INTO BrokerInstrument (Symbol, Kind, Country, Currency, Ticker) VALUES (?, ?, ?, ?, ?)",
            settings.Symbol, settings.Kind?.ToString(), Clean(settings.Country), Clean(settings.Currency)?.ToUpperInvariant(), Clean(settings.Ticker)?.ToUpperInvariant()).ConfigureAwait(false);
    }

    private static BrokerTransaction ToDomain(TransactionRow r)
    {
        var shares = Dec(r.Shares);
        var amount = Dec(r.Amount);
        return new BrokerTransaction(
            r.Key, Utc(r.TimeUtcTicks), TradeRepublicCsv.Classify(r.Category, r.Type, amount, shares, r.Symbol), r.Category, r.Type, r.Symbol, r.Name,
            shares, DecOrNull(r.Price), amount, Dec(r.Fee), Dec(r.Tax), r.Currency)
        {
            AssetClass = r.AssetClass,
            OriginalAmount = DecOrNull(r.OriginalAmount),
            OriginalCurrency = r.OriginalCurrency,
            FxRate = DecOrNull(r.FxRate),
            Description = r.Description,
        };
    }

    private static DateTimeOffset Utc(long ticks) => new(ticks, TimeSpan.Zero);

    private static DateTimeOffset? UtcOrNull(long? ticks) => ticks is { } t ? Utc(t) : null;

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? Text(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static decimal Dec(string value) => decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static decimal? DecOrNull(string? value) => string.IsNullOrEmpty(value) ? null : Dec(value);

    private sealed class TransactionRow
    {
        public string Key { get; set; } = string.Empty;

        public long TimeUtcTicks { get; set; }

        public string Category { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public string? Symbol { get; set; }

        public string? Name { get; set; }

        public string? AssetClass { get; set; }

        public string Shares { get; set; } = "0";

        public string? Price { get; set; }

        public string Amount { get; set; } = "0";

        public string Fee { get; set; } = "0";

        public string Tax { get; set; } = "0";

        public string Currency { get; set; } = "EUR";

        public string? OriginalAmount { get; set; }

        public string? OriginalCurrency { get; set; }

        public string? FxRate { get; set; }

        public string? Description { get; set; }
    }

    private sealed class ImportRow
    {
        public string Id { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;

        public long ImportedUtcTicks { get; set; }

        public int Added { get; set; }

        public int Skipped { get; set; }

        public long? FromUtcTicks { get; set; }

        public long? ToUtcTicks { get; set; }
    }

    private sealed class InstrumentRow
    {
        public string Symbol { get; set; } = string.Empty;

        public string? Kind { get; set; }

        public string? Country { get; set; }

        public string? Currency { get; set; }

        public string? Ticker { get; set; }
    }
}

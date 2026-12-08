using System.Globalization;
using LifeDashboard.Core.Finance;
using SQLite;

namespace LifeDashboard.Infrastructure.Persistence;

/// <summary>Depot und Bankbuchungen des Benutzers (Tabellen "Holding" und "BankTransaction", nur in seiner Datenbank).</summary>
public sealed class SqliteFinanceStore(SqliteDatabase database)
{
    private const string DateFormat = "yyyy-MM-dd";

    public async Task<IReadOnlyList<Holding>> GetHoldingsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<HoldingRow>("SELECT * FROM Holding ORDER BY CreatedUtcTicks").ConfigureAwait(false);
        return [.. rows.Select(r => new Holding(r.Id, r.Symbol, r.Name, Dec(r.Quantity), Dec(r.BuyPrice), new DateTimeOffset(r.CreatedUtcTicks, TimeSpan.Zero)))];
    }

    public async Task SaveHoldingAsync(Holding holding)
    {
        ArgumentNullException.ThrowIfNull(holding);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync(
            "INSERT OR REPLACE INTO Holding (Id, Symbol, Name, Quantity, BuyPrice, CreatedUtcTicks) VALUES (?, ?, ?, ?, ?, ?)",
            holding.Id, holding.Symbol, holding.Name, Text(holding.Quantity), Text(holding.BuyPrice), holding.CreatedUtc.UtcTicks).ConfigureAwait(false);
    }

    public async Task<bool> DeleteHoldingAsync(string id)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync("DELETE FROM Holding WHERE Id = ?", id).ConfigureAwait(false) > 0;
    }

    /// <summary>Buchungen in einem Zeitraum (inklusive), neueste zuerst.</summary>
    public async Task<IReadOnlyList<BankTransaction>> GetTransactionsAsync(DateOnly from, DateOnly to)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var rows = await db.QueryAsync<TransactionRow>(
            "SELECT * FROM BankTransaction WHERE Date >= ? AND Date <= ? ORDER BY Date DESC",
            from.ToString(DateFormat, CultureInfo.InvariantCulture),
            to.ToString(DateFormat, CultureInfo.InvariantCulture)).ConfigureAwait(false);
        return [.. rows.Select(ToDomain)];
    }

    /// <summary>Monate mit Buchungen (neueste zuerst), für die Monatsauswahl.</summary>
    public async Task<IReadOnlyList<(int Year, int Month)>> GetMonthsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var months = await db.QueryScalarsAsync<string>("SELECT DISTINCT substr(Date, 1, 7) FROM BankTransaction ORDER BY 1 DESC").ConfigureAwait(false);
        return [.. months.Select(m => (int.Parse(m[..4], CultureInfo.InvariantCulture), int.Parse(m[5..7], CultureInfo.InvariantCulture)))];
    }

    /// <summary>Neue Buchungen übernehmen; schon vorhandene (gleiche ID) bleiben mit ihrer Kategorie. Liefert die Zahl der neuen.</summary>
    public async Task<int> ImportAsync(IReadOnlyList<BankTransaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        var added = 0;
        await db.RunInTransactionAsync(tx =>
        {
            foreach (var t in transactions)
            {
                added += tx.Execute(
                    "INSERT OR IGNORE INTO BankTransaction (Id, Date, Amount, Text, Category) VALUES (?, ?, ?, ?, ?)",
                    t.Id, t.Date.ToString(DateFormat, CultureInfo.InvariantCulture), Text(t.Amount), t.Text, t.Category);
            }
        }).ConfigureAwait(false);
        return added;
    }

    public async Task SetCategoryAsync(string id, string category)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.ExecuteAsync("UPDATE BankTransaction SET Category = ? WHERE Id = ?", category, id).ConfigureAwait(false);
    }

    /// <summary>Wendet eine neue Regel auf alle Buchungen an, deren Text das Stichwort enthält. Liefert die Zahl der geänderten.</summary>
    public async Task<int> ApplyRuleAsync(CategoryRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync(
            "UPDATE BankTransaction SET Category = ? WHERE instr(lower(Text), ?) > 0",
            rule.Category, rule.Keyword.Trim().ToLowerInvariant()).ConfigureAwait(false);
    }

    /// <summary>Alle Bankbuchungen löschen (Depot bleibt).</summary>
    public async Task<int> ClearTransactionsAsync()
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        return await db.ExecuteAsync("DELETE FROM BankTransaction").ConfigureAwait(false);
    }

    private static BankTransaction ToDomain(TransactionRow r) => new(
        r.Id, DateOnly.ParseExact(r.Date, DateFormat, CultureInfo.InvariantCulture), Dec(r.Amount), r.Text, r.Category);

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static decimal Dec(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    [Preserve(AllMembers = true)]
    internal sealed class HoldingRow
    {
        public string Id { get; set; } = string.Empty;

        public string Symbol { get; set; } = string.Empty;

        public string? Name { get; set; }

        public string Quantity { get; set; } = "0";

        public string BuyPrice { get; set; } = "0";

        public long CreatedUtcTicks { get; set; }
    }

    [Preserve(AllMembers = true)]
    internal sealed class TransactionRow
    {
        public string Id { get; set; } = string.Empty;

        public string Date { get; set; } = string.Empty;

        public string Amount { get; set; } = "0";

        public string Text { get; set; } = string.Empty;

        public string Category { get; set; } = string.Empty;
    }
}

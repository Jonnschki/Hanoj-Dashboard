using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Gelesener Export: Buchungen in Dateireihenfolge, dazu Hinweise zu Zeilen, die übersprungen wurden.</summary>
public sealed record BrokerFile(IReadOnlyList<BrokerTransaction> Transactions, IReadOnlyList<string> Warnings);

/// <summary>
/// Liest den „Transaktionsexport“ von Trade Republic (CSV, UTF-8, Komma oder Semikolon, Dezimalpunkt, Zeit ISO-8601 UTC).
/// Spalten werden über ihre Namen gefunden (datetime, category, type, amount, currency, shares, price, fee, tax, symbol,
/// name, asset_class, original_amount, original_currency, fx_rate, description, id), die Reihenfolge ist egal.
/// Jede Buchung bekommt einen stabilen Schlüssel (Transaktions-ID, sonst Fingerabdruck der Zeile), damit ein späterer
/// Export mit überlappendem Zeitraum nichts doppelt erfasst.
/// </summary>
public static class TradeRepublicCsv
{
    /// <summary>Größte erlaubte Datei (ein mehrjähriger Export hat wenige MB).</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    private static readonly string[] Required = ["datetime", "category", "type", "amount", "currency"];
    private static readonly string[] IdHeaders = ["id", "transaction_id", "transactionid", "uuid", "reference", "reference_id", "event_id"];

    public static Result<BrokerFile> Parse(string? content)
    {
        var text = (content ?? string.Empty).TrimStart('\uFEFF');
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var rows = BankCsv.Rows(text, delimiter).ToList();
        if (rows.Count == 0)
        {
            return Fail("Die Datei ist leer.");
        }

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        var missing = Required.Where(r => !header.Contains(r)).ToList();
        if (missing.Count > 0)
        {
            return Fail($"Das sieht nicht nach einem Trade-Republic-Transaktionsexport aus (es fehlen die Spalten {string.Join(", ", missing)}).");
        }

        int Col(string name) => header.IndexOf(name);
        var idColumn = IdHeaders.Select(Col).FirstOrDefault(i => i >= 0, -1);
        if (idColumn < 0)
        {
            // Ohne benannte ID-Spalte: eine Spalte, in der (fast) nur UUIDs stehen.
            idColumn = Enumerable.Range(0, header.Count)
                .FirstOrDefault(i => rows.Skip(1).Take(50).Count(r => i < r.Count && Guid.TryParse(r[i], out _)) is var n && n > 0 && n >= Math.Min(rows.Count - 1, 50) * 0.9, -1);
        }

        var transactions = new List<BrokerTransaction>();
        var warnings = new List<string>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var line = 1; line < rows.Count; line++)
        {
            var row = rows[line];
            string? Get(string name) => Col(name) is var i && i >= 0 && i < row.Count && !string.IsNullOrWhiteSpace(row[i]) ? row[i].Trim() : null;

            if (!DateTimeOffset.TryParse(Get("datetime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time))
            {
                warnings.Add($"Zeile {line + 1}: Datum unlesbar, übersprungen.");
                continue;
            }

            var category = (Get("category") ?? string.Empty).ToUpperInvariant();
            var type = (Get("type") ?? string.Empty).ToUpperInvariant();
            var symbol = Get("symbol")?.ToUpperInvariant();
            var shares = Math.Abs(Dec(Get("shares")) ?? 0);
            var kind = Classify(category, type, Dec(Get("amount")) ?? 0, shares, symbol);

            // Schlüssel: Transaktions-ID, sonst Fingerabdruck. Gleiche Zeilen in einer Datei werden durchgezählt,
            // damit echte Doppelbuchungen erhalten bleiben und beim nächsten Export wiedererkannt werden.
            var baseKey = idColumn >= 0 && idColumn < row.Count && !string.IsNullOrWhiteSpace(row[idColumn])
                ? "id:" + row[idColumn].Trim()
                : "fp:" + Fingerprint(row);
            var occurrence = seen[baseKey] = seen.GetValueOrDefault(baseKey) + 1;
            var key = occurrence == 1 ? baseKey : $"{baseKey}#{occurrence}";

            transactions.Add(new BrokerTransaction(
                key,
                time.ToUniversalTime(),
                kind,
                category,
                type,
                symbol,
                Get("name"),
                shares,
                Dec(Get("price")),
                Dec(Get("amount")) ?? 0,
                Dec(Get("fee")) ?? 0,
                Dec(Get("tax")) ?? 0,
                (Get("currency") ?? "EUR").ToUpperInvariant())
            {
                AssetClass = Get("asset_class")?.ToUpperInvariant(),
                OriginalAmount = Dec(Get("original_amount")),
                OriginalCurrency = Get("original_currency")?.ToUpperInvariant(),
                FxRate = Dec(Get("fx_rate")),
                Description = Get("description"),
            });

            if (kind == BrokerKind.Other)
            {
                warnings.Add($"Zeile {line + 1}: {category}/{type} ({Get("name") ?? "ohne Namen"}) ist nicht zugeordnet und wird nicht verrechnet.");
            }
        }

        return transactions.Count == 0 && warnings.Count > 0
            ? Fail("Keine lesbaren Buchungen gefunden. " + warnings[0])
            : Result<BrokerFile>.Success(new BrokerFile(transactions, warnings));
    }

    /// <summary>Ordnet Kategorie und Typ des Exports einer <see cref="BrokerKind"/> zu.</summary>
    public static BrokerKind Classify(string category, string type, decimal amount, decimal shares, string? symbol)
    {
        switch (category)
        {
            case "TRADING":
                return type switch
                {
                    "BUY" => BrokerKind.Buy,
                    "SELL" => BrokerKind.Sell,
                    _ when type.Contains("CANCEL", StringComparison.Ordinal) => BrokerKind.Cancelled,
                    _ => BrokerKind.Other,
                };
            case "DELIVERY":
                return type.Contains("RECEIPT", StringComparison.Ordinal) || type.Contains("INBOUND", StringComparison.Ordinal) ? BrokerKind.DeliveryIn : BrokerKind.Other;
            case "CORPORATE_ACTION":
                return type is "REDEMPTION" or "FINAL_MATURITY" && shares > 0 ? BrokerKind.Redemption : BrokerKind.Other;
        }

        return type switch
        {
            "DIVIDEND" or "DISTRIBUTION" or "DIVIDEND_EQUIVALENT_PAYMENT" => BrokerKind.Dividend,
            "INTEREST_PAYMENT" or "BOND_ACCRUED_INTEREST" => BrokerKind.Interest,
            "FINAL_MATURITY" or "TILG" or "EARLY_REDEMPTION" when shares > 0 => BrokerKind.Redemption,
            "BENEFITS_SAVEBACK" or "BONUS" or "REFERRAL" or "STOCKPERK" or "KINDERGELD_BONUS" or "COMPENSATION" or "ADDITIONAL_INCOME" or "GIFT" => BrokerKind.Bonus,
            "CUSTOMER_INBOUND" or "CUSTOMER_INPAYMENT" or "TRANSFER_INBOUND" or "TRANSFER_INSTANT_INBOUND" or "TRANSFER_IN" or "GENERAL_INBOUND"
                or "VIBAN_TRANSFER_INBOUND" or "TRANSFER_DIRECT_DEBIT_INBOUND" => BrokerKind.Deposit,
            "CUSTOMER_OUTBOUND_REQUEST" or "TRANSFER_OUTBOUND" or "TRANSFER_INSTANT_OUTBOUND" or "TRANSFER_OUT" or "VIBAN_TRANSFER_OUTBOUND" => BrokerKind.Withdrawal,
            "CUSTOMER_INPAYMENT_REVERSAL" => BrokerKind.Withdrawal,
            "FEE" or "CARD_ORDERING_FEE" => BrokerKind.Fee,
            "TAX" or "TAX_OPTIMIZATION" or "EARNINGS" or "PRE_DETERMINED_TAX_BASE" or "SEC_ACCOUNT" => BrokerKind.Tax,
            _ when type.StartsWith("CARD_", StringComparison.Ordinal) => BrokerKind.Card,
            _ when category == "CASH" && symbol is null => amount >= 0 ? BrokerKind.Deposit : BrokerKind.Withdrawal,
            _ => BrokerKind.Other,
        };
    }

    /// <summary>Zahl mit Dezimalpunkt (Export) – zur Sicherheit auch mit Dezimalkomma.</summary>
    private static decimal? Dec(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var v = value.Trim().Replace("\u2212", "-", StringComparison.Ordinal);
        if (v.Contains(',', StringComparison.Ordinal) && !v.Contains('.', StringComparison.Ordinal))
        {
            v = v.Replace(',', '.');
        }

        return decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string Fingerprint(IReadOnlyList<string> row)
    {
        var canonical = string.Join('\u001F', row.Select(f => f.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..24];
    }

    private static Result<BrokerFile> Fail(string message) => Result<BrokerFile>.Failure(new Error("broker.csv", message));
}

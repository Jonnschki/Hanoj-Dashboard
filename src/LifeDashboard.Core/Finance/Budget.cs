using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Finance;

/// <summary>Eine Buchung vom Bankkonto (Betrag negativ = Ausgabe).</summary>
public sealed record BankTransaction(string Id, DateOnly Date, decimal Amount, string Text, string Category);

/// <summary>Eigene Regel: Text enthält <see cref="Keyword"/> → <see cref="Category"/>.</summary>
public sealed record CategoryRule(string Keyword, string Category);

/// <summary>Monatsbudget einer Kategorie.</summary>
public sealed record BudgetLimit(string Category, decimal MonthlyLimit);

/// <summary>Welche Spalten der CSV-Datei was enthalten (0-basiert). Wird je Konto gemerkt.</summary>
public sealed record CsvMapping(char Delimiter, int DateColumn, int AmountColumn, IReadOnlyList<int> TextColumns, bool HasHeader = true);

/// <summary>Kopfzeile, erste Zeilen und geratene Zuordnung einer CSV-Datei.</summary>
public sealed record CsvPreview(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows, CsvMapping Guess);

/// <summary>Ergebnis des Einlesens: erkannte Buchungen und Zahl der Zeilen, die nicht passten.</summary>
public sealed record CsvImport(IReadOnlyList<BankTransaction> Transactions, int Skipped);

/// <summary>Kategorien und Zuordnung per Stichwort.</summary>
public static class Categories
{
    public const string Income = "Einkommen";
    public const string Transfer = "Umbuchung";
    public const string Other = "Sonstiges";

    public static readonly IReadOnlyList<string> All =
    [
        "Lebensmittel", "Wohnen & Energie", "Mobilität", "Restaurant & Lieferung", "Shopping", "Abos & Medien",
        "Freizeit & Sport", "Gesundheit", "Versicherung", "Bargeld", Income, Transfer, Other,
    ];

    // Stichwörter für Österreich; eigene Regeln gehen immer vor.
    private static readonly (string Keyword, string Category)[] Defaults =
    [
        ("billa", "Lebensmittel"), ("spar ", "Lebensmittel"), ("eurospar", "Lebensmittel"), ("interspar", "Lebensmittel"), ("hofer", "Lebensmittel"),
        ("lidl", "Lebensmittel"), ("penny", "Lebensmittel"), ("merkur", "Lebensmittel"), ("mpreis", "Lebensmittel"), ("unimarkt", "Lebensmittel"), ("bipa", "Lebensmittel"), ("dm drogerie", "Lebensmittel"),
        ("miete", "Wohnen & Energie"), ("wien energie", "Wohnen & Energie"), ("verbund", "Wohnen & Energie"), ("evn", "Wohnen & Energie"), ("strom", "Wohnen & Energie"), ("hausverwaltung", "Wohnen & Energie"), ("betriebskosten", "Wohnen & Energie"),
        ("öbb", "Mobilität"), ("oebb", "Mobilität"), ("wiener linien", "Mobilität"), ("omv", "Mobilität"), ("bp ", "Mobilität"), ("shell", "Mobilität"), ("eni ", "Mobilität"), ("jet tankstelle", "Mobilität"), ("asfinag", "Mobilität"), ("uber", "Mobilität"), ("parken", "Mobilität"),
        ("mjam", "Restaurant & Lieferung"), ("foodora", "Restaurant & Lieferung"), ("lieferando", "Restaurant & Lieferung"), ("restaurant", "Restaurant & Lieferung"), ("gasthaus", "Restaurant & Lieferung"), ("café", "Restaurant & Lieferung"), ("cafe ", "Restaurant & Lieferung"), ("mcdonald", "Restaurant & Lieferung"),
        ("amazon prime", "Abos & Medien"), ("netflix", "Abos & Medien"), ("spotify", "Abos & Medien"), ("disney", "Abos & Medien"), ("apple.com", "Abos & Medien"), ("google", "Abos & Medien"), ("magenta", "Abos & Medien"), ("a1 telekom", "Abos & Medien"), ("drei ", "Abos & Medien"), ("orf", "Abos & Medien"),
        ("amazon", "Shopping"), ("zalando", "Shopping"), ("ikea", "Shopping"), ("mediamarkt", "Shopping"), ("h&m", "Shopping"), ("decathlon", "Freizeit & Sport"),
        ("fitness", "Freizeit & Sport"), ("strava", "Freizeit & Sport"), ("kino", "Freizeit & Sport"),
        ("apotheke", "Gesundheit"), ("arzt", "Gesundheit"), ("ordination", "Gesundheit"), ("ögk", "Gesundheit"),
        ("versicherung", "Versicherung"), ("uniqa", "Versicherung"), ("generali", "Versicherung"), ("wiener städtische", "Versicherung"), ("allianz", "Versicherung"),
        ("bankomat", "Bargeld"), ("geldautomat", "Bargeld"), ("atm", "Bargeld"),
        ("gehalt", Income), ("lohn", Income), ("bezug", Income),
    ];

    /// <summary>Kategorie für eine Buchung: eigene Regeln, dann Stichwörter, dann Einkommen (Gutschrift) bzw. Sonstiges.</summary>
    public static string For(string text, decimal amount, IEnumerable<CategoryRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var haystack = " " + (text ?? string.Empty).ToLowerInvariant() + " ";
        foreach (var rule in rules)
        {
            if (!string.IsNullOrWhiteSpace(rule.Keyword) && haystack.Contains(rule.Keyword.Trim().ToLowerInvariant(), StringComparison.Ordinal))
            {
                return rule.Category;
            }
        }

        foreach (var (keyword, category) in Defaults)
        {
            if (haystack.Contains(keyword, StringComparison.Ordinal))
            {
                return category == Income && amount < 0 ? Other : category;
            }
        }

        return amount > 0 ? Income : Other;
    }
}

/// <summary>Liest CSV-Exporte beliebiger Banken (Spalten wählbar, Datum und Beträge im deutschen oder englischen Format).</summary>
public static class BankCsv
{
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly string[] DateFormats = ["dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "yyyy-MM-dd", "dd/MM/yyyy", "yyyyMMdd", "dd-MM-yyyy"];
    private static readonly string[] DateHeaders = ["buchungsdatum", "buchungstag", "datum", "valuta", "valutadatum", "date", "booking date", "wertstellung"];
    private static readonly string[] AmountHeaders = ["betrag", "amount", "umsatz", "betrag (eur)", "betrag eur", "summe"];
    private static readonly string[] TextHeaders = ["partnername", "auftraggeber", "empfänger", "zahlungsempfänger", "name", "buchungstext", "verwendungszweck", "beschreibung", "text", "payee", "description", "zahlungsreferenz", "details"];

    /// <summary>Kopfzeile und erste Zeilen zeigen, Trennzeichen und Spalten raten.</summary>
    public static Result<CsvPreview> Preview(string content)
    {
        var lines = Rows(content, Detect(content)).ToList();
        if (lines.Count < 2)
        {
            return Result<CsvPreview>.Failure(new Error("csv.empty", "Die Datei enthält keine Buchungen (mindestens Kopfzeile und eine Zeile)."));
        }

        var delimiter = Detect(content);
        var header = lines[0];
        var rows = lines.Skip(1).Take(5).ToList();
        var lower = header.Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Find(string[] names, Func<int, bool> fallback)
        {
            foreach (var name in names)
            {
                var exact = lower.IndexOf(name);
                if (exact >= 0)
                {
                    return exact;
                }
            }

            foreach (var name in names)
            {
                var partial = lower.FindIndex(h => h.Contains(name, StringComparison.Ordinal));
                if (partial >= 0)
                {
                    return partial;
                }
            }

            return Enumerable.Range(0, header.Count).FirstOrDefault(fallback, -1);
        }

        var date = Find(DateHeaders, i => rows.All(r => i < r.Count && TryDate(r[i], out _)));
        var amount = Find(AmountHeaders, i => i != date && rows.All(r => i < r.Count && TryAmount(r[i], out _)));
        var text = TextHeaders.Select(n => lower.IndexOf(n)).Where(i => i >= 0 && i != date && i != amount).Distinct().Take(2).ToList();
        if (text.Count == 0)
        {
            var longest = Enumerable.Range(0, header.Count).Where(i => i != date && i != amount)
                .OrderByDescending(i => rows.Sum(r => i < r.Count ? r[i].Length : 0)).FirstOrDefault(-1);
            if (longest >= 0)
            {
                text.Add(longest);
            }
        }

        return Result<CsvPreview>.Success(new CsvPreview(header, rows, new CsvMapping(delimiter, Math.Max(date, 0), Math.Max(amount, 0), text)));
    }

    /// <summary>Alle Zeilen nach der Zuordnung einlesen. Gleiche Buchungen bekommen bei jedem Import dieselbe ID (keine Doppelten).</summary>
    public static CsvImport Parse(string content, CsvMapping mapping, IEnumerable<CategoryRule> rules)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var ruleList = rules.ToList();
        var result = new List<BankTransaction>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var row in Rows(content, mapping.Delimiter).Skip(mapping.HasHeader ? 1 : 0))
        {
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            if (mapping.DateColumn >= row.Count || mapping.AmountColumn >= row.Count
                || !TryDate(row[mapping.DateColumn], out var date) || !TryAmount(row[mapping.AmountColumn], out var amount))
            {
                skipped++;
                continue;
            }

            var text = string.Join(" · ", mapping.TextColumns.Where(i => i < row.Count).Select(i => Clean(row[i])).Where(t => t.Length > 0));
            text = text.Length > 300 ? text[..300] : text;
            var key = FormattableString.Invariant($"{date:yyyy-MM-dd}|{amount}|{text}");
            var occurrence = seen[key] = seen.GetValueOrDefault(key) + 1; // zwei gleiche Kaffees am selben Tag bleiben zwei
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{key}|{occurrence}")))[..32];
            result.Add(new BankTransaction(id, date, amount, text, Categories.For(text, amount, ruleList)));
        }

        return new CsvImport(result, skipped);
    }

    public static bool TryDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact((value ?? string.Empty).Trim().Trim('"'), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>"-1.234,56", "1234.56", "−12,30 €", "1,234.56", "(12.30)" …</summary>
    public static bool TryAmount(string? value, out decimal amount)
    {
        amount = 0;
        var s = new string((value ?? string.Empty).Trim().Where(c => !char.IsWhiteSpace(c) && c is not '€' and not '\'').ToArray())
            .Replace('−', '-').Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase);
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            s = s[1..^1];
        }

        if (s.EndsWith('-'))
        {
            negative = true;
            s = s[..^1];
        }

        if (s.Length == 0 || s.Any(c => !char.IsDigit(c) && c is not '.' and not ',' and not '-' and not '+'))
        {
            return false;
        }

        // Das letzte Trennzeichen mit 1–2 Ziffern danach ist das Dezimalzeichen, alle anderen sind Tausender.
        var lastSep = s.LastIndexOfAny(['.', ',']);
        var decimals = lastSep >= 0 && s.Length - lastSep - 1 is 1 or 2;
        var normalized = decimals
            ? s[..lastSep].Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty, StringComparison.Ordinal) + "." + s[(lastSep + 1)..]
            : s.Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
        {
            return false;
        }

        amount = negative ? -Math.Abs(amount) : amount;
        return true;
    }

    private static string Clean(string value) => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static char Detect(string content)
    {
        var first = (content ?? string.Empty).TrimStart('﻿').Split('\n').FirstOrDefault() ?? string.Empty;
        return new[] { ';', '\t', ',' }.MaxBy(c => first.Count(x => x == c));
    }

    /// <summary>CSV mit Anführungszeichen ("a;b" bleibt ein Feld, "" ist ein Anführungszeichen), Zeilenumbrüche in Feldern erlaubt.</summary>
    private static IEnumerable<IReadOnlyList<string>> Rows(string content, char delimiter)
    {
        var text = (content ?? string.Empty).TrimStart('﻿');
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == delimiter)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                field.Clear();
                if (row.Count > 1 || row[0].Length > 0)
                {
                    yield return row;
                }

                row = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            yield return row;
        }
    }
}

/// <summary>Ein Monat im Überblick.</summary>
public sealed record BudgetCategory(string Category, decimal Spent, decimal? Limit)
{
    public int? Percent => Limit is > 0 ? (int)Math.Min(999, Spent * 100 / Limit.Value) : null;

    public bool Over => Limit is { } l && l > 0 && Spent > l;
}

public sealed record BudgetMonth(int Year, int Month, decimal Income, decimal Expenses, IReadOnlyList<BudgetCategory> Categories, IReadOnlyList<BankTransaction> Transactions)
{
    public decimal Balance => Income - Expenses;

    /// <summary>Einnahmen, Ausgaben je Kategorie (netto, Erstattungen mindern) und Limits. Umbuchungen zählen nicht.</summary>
    public static BudgetMonth For(IEnumerable<BankTransaction> transactions, int year, int month, IEnumerable<BudgetLimit> limits)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var list = transactions.Where(t => t.Date.Year == year && t.Date.Month == month).OrderByDescending(t => t.Date).ThenBy(t => t.Amount).ToList();
        var counted = list.Where(t => t.Category != Finance.Categories.Transfer).ToList();
        var limitMap = limits.Where(l => l.MonthlyLimit > 0).GroupBy(l => l.Category).ToDictionary(g => g.Key, g => g.First().MonthlyLimit);
        var spent = counted.Where(t => t.Category != Finance.Categories.Income)
            .GroupBy(t => t.Category)
            .ToDictionary(g => g.Key, g => -g.Sum(t => t.Amount));
        var categories = spent.Keys.Union(limitMap.Keys)
            .Select(c => new BudgetCategory(c, Math.Max(0, spent.GetValueOrDefault(c)), limitMap.TryGetValue(c, out var l) ? l : null))
            .Where(c => c.Spent > 0 || c.Limit is not null)
            .OrderByDescending(c => c.Spent)
            .ThenBy(c => c.Category, StringComparer.Ordinal)
            .ToList();
        return new BudgetMonth(
            year,
            month,
            counted.Where(t => t.Category == Finance.Categories.Income).Sum(t => t.Amount),
            spent.Values.Sum(v => Math.Max(0, v)), // netto je Kategorie (Erstattungen mindern), wie in der Kategorienliste
            categories,
            list);
    }
}

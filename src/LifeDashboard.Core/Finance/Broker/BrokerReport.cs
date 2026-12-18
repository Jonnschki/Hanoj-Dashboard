namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Woher der Wert einer Position kommt.</summary>
public enum PriceSource
{
    /// <summary>Aktueller Kurs über den hinterlegten Ticker.</summary>
    Quote,

    /// <summary>Kurs der letzten Order im Export.</summary>
    LastTrade,

    /// <summary>Kein Kurs: Wert = Einstand.</summary>
    Cost,
}

/// <summary>Eine Position (offen oder geschlossen) mit allen Buchungen zum Wertpapier. Beträge in EUR.</summary>
public sealed record BrokerPosition(
    InstrumentProfile Profile,
    decimal Shares,
    decimal Cost,
    decimal Realized,
    decimal Dividends,
    decimal Interest,
    decimal Taxes,
    decimal Fees,
    decimal? Price,
    PriceSource PriceSource,
    IReadOnlyList<BrokerTransaction> Transactions)
{
    public bool IsOpen => Shares > 0;

    public decimal Value => Price is { } p ? Shares * p : Cost;

    public decimal Unrealized => Value - Cost;

    public decimal? UnrealizedPercent => Cost > 0 ? Unrealized / Cost * 100 : null;

    public decimal? AveragePrice => Shares > 0 ? Cost / Shares : null;

    /// <summary>Gesamtergebnis: Kursgewinn (offen + realisiert) + Erträge, nach Gebühren (Steuern separat).</summary>
    public decimal TotalReturn => Unrealized + Realized + Dividends + Interest;
}

/// <summary>Anteil an der Auswertung (z. B. Land „USA“ 42 %).</summary>
public sealed record AllocationSlice(string Label, decimal Value, decimal Percent);

/// <summary>Erträge eines Zeitraums (brutto) und die darauf gebuchten Steuern.</summary>
public sealed record IncomePeriod(int Year, int Month, decimal Dividends, decimal Interest, decimal Bonus, decimal Taxes)
{
    public decimal Total => Dividends + Interest + Bonus;
}

/// <summary>Gesamtauswertung aller erfassten Buchungen.</summary>
public sealed record BrokerReport(
    IReadOnlyList<BrokerPosition> Open,
    IReadOnlyList<BrokerPosition> Closed,
    decimal Invested,
    decimal Value,
    decimal Realized,
    decimal Dividends,
    decimal Interest,
    decimal Bonus,
    decimal Fees,
    decimal Taxes,
    decimal Deposits,
    decimal Withdrawals,
    decimal CardSpending,
    decimal Cash,
    IReadOnlyList<IncomePeriod> ByYear,
    IReadOnlyList<IncomePeriod> ByMonth,
    IReadOnlyList<AllocationSlice> ByCountry,
    IReadOnlyList<AllocationSlice> ByCurrency,
    IReadOnlyList<AllocationSlice> ByKind,
    IReadOnlyList<AllocationSlice> ByPosition,
    int Unassigned,
    DateTimeOffset? From,
    DateTimeOffset? To)
{
    public decimal Unrealized => Value - Invested;

    public decimal? UnrealizedPercent => Invested > 0 ? Unrealized / Invested * 100 : null;

    /// <summary>Erträge gesamt (Dividenden, Zinsen, Prämien), brutto.</summary>
    public decimal Income => Dividends + Interest + Bonus;

    /// <summary>
    /// Rechnet alles aus den Buchungen: Stücke und Einstand nach Durchschnittskosten (inkl. Kaufgebühren),
    /// realisierte Gewinne bei Verkäufen (nach Verkaufsgebühren, vor Steuern), Erträge, Gebühren, Steuern.
    /// Bewertet wird mit <paramref name="pricesEur"/> (ISIN → aktueller Kurs in EUR), sonst mit dem letzten
    /// Orderkurs aus dem Export, sonst zum Einstand. Gewichte der Allokation = Wert der offenen Positionen.
    /// </summary>
    public static BrokerReport Build(
        IEnumerable<BrokerTransaction> transactions,
        IReadOnlyDictionary<string, InstrumentSettings> settings,
        IReadOnlyDictionary<string, decimal> pricesEur,
        DateTimeOffset nowUtc,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(pricesEur);
        ArgumentNullException.ThrowIfNull(zone);
        var all = transactions.OrderBy(t => t.TimeUtc).ToList();
        var investment = all.Where(t => t.IsInvestment && t.Kind != BrokerKind.Other).ToList();

        var positions = investment
            .Where(t => !string.IsNullOrEmpty(t.Symbol))
            .GroupBy(t => t.Symbol!, StringComparer.Ordinal)
            .Select(g => Position(g.Key, g.ToList(), settings.GetValueOrDefault(g.Key), pricesEur))
            .ToList();
        var open = positions.Where(p => p.IsOpen).OrderByDescending(p => p.Value).ToList();
        var closed = positions.Where(p => !p.IsOpen).OrderByDescending(p => p.Transactions[^1].TimeUtc).ToList();

        static decimal Sum(IEnumerable<BrokerTransaction> rows, BrokerKind kind) => rows.Where(t => t.Kind == kind).Sum(t => t.Amount);
        var fees = investment.Sum(t => t.Fee) + Sum(investment, BrokerKind.Fee);
        var taxes = investment.Sum(t => t.Tax) + Sum(investment, BrokerKind.Tax);

        var value = open.Sum(p => p.Value);
        IReadOnlyList<AllocationSlice> Slices(Func<BrokerPosition, string> label) => [.. open
            .GroupBy(label, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new AllocationSlice(g.Key, g.Sum(p => p.Value), value > 0 ? g.Sum(p => p.Value) / value * 100 : 0))
            .OrderByDescending(s => s.Value)];

        IncomePeriod Period(int year, int month, IEnumerable<BrokerTransaction> rows)
        {
            var list = rows.ToList();
            return new IncomePeriod(year, month, Sum(list, BrokerKind.Dividend), Sum(list, BrokerKind.Interest), Sum(list, BrokerKind.Bonus),
                list.Sum(t => t.Tax) + Sum(list, BrokerKind.Tax));
        }

        DateOnly Local(DateTimeOffset t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).Date);
        var byYear = investment.GroupBy(t => Local(t.TimeUtc).Year).OrderBy(g => g.Key).Select(g => Period(g.Key, 0, g)).ToList();
        var thisMonth = Local(nowUtc);
        var byMonth = Enumerable.Range(0, 12)
            .Select(i => new DateOnly(thisMonth.Year, thisMonth.Month, 1).AddMonths(i - 11))
            .Select(m => Period(m.Year, m.Month, investment.Where(t => Local(t.TimeUtc) is var d && d.Year == m.Year && d.Month == m.Month)))
            .ToList();

        return new BrokerReport(
            open,
            closed,
            open.Sum(p => p.Cost),
            value,
            positions.Sum(p => p.Realized),
            Sum(investment, BrokerKind.Dividend),
            Sum(investment, BrokerKind.Interest),
            Sum(investment, BrokerKind.Bonus),
            fees,
            taxes,
            Sum(all, BrokerKind.Deposit),
            Sum(all, BrokerKind.Withdrawal),
            all.Where(t => t.Kind == BrokerKind.Card).Sum(t => t.CashEffect),
            all.Where(t => t.Kind != BrokerKind.Cancelled).Sum(t => t.CashEffect),
            byYear,
            byMonth,
            Slices(p => p.Profile.Country),
            Slices(p => p.Profile.Currency),
            Slices(p => InstrumentClassifier.KindLabel(p.Profile.Kind)),
            Slices(p => p.Profile.Name),
            all.Count(t => t.Kind == BrokerKind.Other),
            all.Count == 0 ? null : all[0].TimeUtc,
            all.Count == 0 ? null : all[^1].TimeUtc);
    }

    private static BrokerPosition Position(string symbol, List<BrokerTransaction> rows, InstrumentSettings? settings, IReadOnlyDictionary<string, decimal> pricesEur)
    {
        decimal shares = 0, cost = 0, realized = 0, dividends = 0, interest = 0, taxes = 0, fees = 0;
        decimal? lastTrade = null;
        foreach (var t in rows)
        {
            fees += t.Fee;
            taxes += t.Tax;
            switch (t.Kind)
            {
                case BrokerKind.Buy:
                    shares += t.Shares;
                    cost += Math.Abs(t.Amount) + Math.Abs(t.Fee);
                    lastTrade = TradePrice(t) ?? lastTrade;
                    break;
                case BrokerKind.DeliveryIn:
                    shares += t.Shares;
                    cost += t.Price is { } p ? p * t.Shares : 0;
                    lastTrade = t.Price ?? lastTrade;
                    break;
                case BrokerKind.Sell or BrokerKind.Redemption:
                    var sold = Math.Min(t.Shares, shares);
                    var costOut = shares > 0 ? cost / shares * sold : 0;
                    realized += Math.Abs(t.Amount) - Math.Abs(t.Fee) - costOut;
                    shares -= sold;
                    cost -= costOut;
                    lastTrade = TradePrice(t) ?? lastTrade;
                    break;
                case BrokerKind.Dividend:
                    dividends += t.Amount;
                    break;
                case BrokerKind.Interest:
                    interest += t.Amount;
                    break;
            }

            if (shares < 0.00000001m)
            {
                (shares, cost) = (0, 0);
            }
        }

        var profile = InstrumentClassifier.Profile(symbol, rows, settings);
        var (price, source) = pricesEur.TryGetValue(symbol, out var quote) ? (quote, PriceSource.Quote)
            : lastTrade is { } last ? (last, PriceSource.LastTrade)
            : ((decimal?)null, PriceSource.Cost);
        return new BrokerPosition(profile, decimal.Round(shares, 8), cost, realized, dividends, interest, taxes, fees, price, source, rows);
    }

    /// <summary>Kurs je Stück einer Order: aus der Kurs-Spalte, sonst Betrag / Stücke.</summary>
    private static decimal? TradePrice(BrokerTransaction t)
        => t.Price is > 0 ? t.Price : t.Shares > 0 && t.Amount != 0 ? Math.Abs(t.Amount) / t.Shares : null;
}

namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Monat im Verlauf: was in dem Monat netto angelegt wurde und der Stand danach (alles zum Einstand).</summary>
public sealed record InvestedMonth(int Year, int Month, decimal NetInvested, decimal CumulativeInvested, decimal Income, decimal CumulativeIncome);

/// <summary>Kennzahlen über die ganze Laufzeit des Depots.</summary>
public sealed record BrokerPerformance(
    decimal TotalReturn,
    decimal? TotalReturnPercent,
    double? AnnualReturnPercent,
    decimal NetInvested,
    decimal TrailingIncome,
    decimal? YieldOnCostPercent,
    IReadOnlyList<InvestedMonth> History)
{
    /// <summary>
    /// Gesamtergebnis = Wert + alles Zurückgeflossene (Verkäufe, Erträge) − alles Angelegte (Käufe inkl. Gebühren), nach
    /// Steuern. Rendite p. a. ist der interne Zinsfuß (XIRR) dieser Zahlungen mit dem heutigen Wert als Schlusszahlung –
    /// berücksichtigt also, wann Geld angelegt wurde (Sparpläne). Ein-/Auszahlungen aufs Konto und Karte zählen nicht.
    /// </summary>
    public static BrokerPerformance Build(BrokerReport report, IEnumerable<BrokerTransaction> transactions, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(zone);
        var flows = transactions
            .Where(t => t.Kind is BrokerKind.Buy or BrokerKind.Sell or BrokerKind.Redemption or BrokerKind.Dividend or BrokerKind.Interest or BrokerKind.Bonus or BrokerKind.Tax or BrokerKind.Fee)
            .Select(t => (t.TimeUtc, Amount: t.CashEffect))
            .Where(f => f.Amount != 0)
            .OrderBy(f => f.TimeUtc)
            .ToList();

        var paidIn = -flows.Where(f => f.Amount < 0).Sum(f => f.Amount);
        var paidOut = flows.Where(f => f.Amount > 0).Sum(f => f.Amount);
        var total = report.Value + paidOut - paidIn;

        var annual = flows.Count > 0 && flows.Any(f => f.Amount < 0) ? Xirr([.. flows, (nowUtc, report.Value)]) : null;

        var yearAgo = nowUtc.AddYears(-1);
        var trailing = transactions.Where(t => t.TimeUtc > yearAgo && t.Kind is BrokerKind.Dividend or BrokerKind.Interest).Sum(t => t.Amount);
        var trailingDividends = transactions.Where(t => t.TimeUtc > yearAgo && t.Kind == BrokerKind.Dividend).Sum(t => t.Amount);

        return new BrokerPerformance(
            total,
            paidIn > 0 ? total / paidIn * 100 : null,
            annual is { } r ? r * 100 : null,
            report.Invested,
            trailing,
            report.Invested > 0 ? trailingDividends / report.Invested * 100 : null,
            BuildHistory(transactions, nowUtc, zone));
    }

    private static List<InvestedMonth> BuildHistory(IEnumerable<BrokerTransaction> transactions, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        DateOnly Month(DateTimeOffset t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).Date) is var d ? new DateOnly(d.Year, d.Month, 1) : default;
        var rows = transactions.Where(t => t.IsInvestment).ToList();
        if (rows.Count == 0)
        {
            return [];
        }

        var byMonth = rows.GroupBy(t => Month(t.TimeUtc)).ToDictionary(g => g.Key, g => g.ToList());
        var first = byMonth.Keys.Min();
        var last = Month(nowUtc);
        var result = new List<InvestedMonth>();
        decimal invested = 0, income = 0;
        for (var m = first; m <= last; m = m.AddMonths(1))
        {
            var list = byMonth.GetValueOrDefault(m) ?? [];
            var net = -list.Where(t => t.Kind is BrokerKind.Buy or BrokerKind.Sell or BrokerKind.Redemption).Sum(t => t.Amount + t.Fee);
            var earned = list.Where(t => t.Kind is BrokerKind.Dividend or BrokerKind.Interest or BrokerKind.Bonus).Sum(t => t.Amount);
            invested += net;
            income += earned;
            result.Add(new InvestedMonth(m.Year, m.Month, net, invested, earned, income));
        }

        return result;
    }

    /// <summary>Interner Zinsfuß (Jahresrate) unregelmäßiger Zahlungen; null, wenn er nicht bestimmbar ist.</summary>
    public static double? Xirr(IReadOnlyList<(DateTimeOffset Time, decimal Amount)> flows)
    {
        ArgumentNullException.ThrowIfNull(flows);
        if (flows.Count < 2 || !flows.Any(f => f.Amount < 0) || !flows.Any(f => f.Amount > 0))
        {
            return null;
        }

        var start = flows.Min(f => f.Time);
        var points = flows.Select(f => ((f.Time - start).TotalDays / 365.25, (double)f.Amount)).ToList();
        if (points.Max(p => p.Item1) < 1.0 / 365.25)
        {
            return null;
        }

        double Npv(double rate) => points.Sum(p => p.Item2 / Math.Pow(1 + rate, p.Item1));

        // Bisektion: robust, auch bei Sparplänen mit vielen Zahlungen. Bereich −99 % bis +1000 % p. a.
        double lo = -0.99, hi = 10;
        double fLo = Npv(lo), fHi = Npv(hi);
        if (double.IsNaN(fLo) || double.IsNaN(fHi) || Math.Sign(fLo) == Math.Sign(fHi))
        {
            return null;
        }

        for (var i = 0; i < 200 && hi - lo > 1e-9; i++)
        {
            var mid = (lo + hi) / 2;
            var fMid = Npv(mid);
            if (Math.Sign(fMid) == Math.Sign(fLo))
            {
                (lo, fLo) = (mid, fMid);
            }
            else
            {
                hi = mid;
            }
        }

        return (lo + hi) / 2;
    }
}

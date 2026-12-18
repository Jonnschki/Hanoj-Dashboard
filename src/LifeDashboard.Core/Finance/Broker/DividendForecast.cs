namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Eine erwartete Ausschüttung: Wertpapier, Monat und Betrag (brutto, in EUR).</summary>
public sealed record ExpectedPayment(string Symbol, string Name, int Year, int Month, decimal Amount, decimal PerShare);

/// <summary>Erwartete Ausschüttungen eines Monats.</summary>
public sealed record ForecastMonth(int Year, int Month, decimal Amount, IReadOnlyList<ExpectedPayment> Payments);

/// <summary>Prognose der Ausschüttungen der nächsten 12 Monate.</summary>
public sealed record DividendForecast(IReadOnlyList<ForecastMonth> Months, decimal Total)
{
    /// <summary>
    /// Annahme: Jedes Wertpapier zahlt wie in den letzten 12 Monaten – gleicher Monat, gleicher Betrag je Stück – und die
    /// heutige Stückzahl bleibt. Der Betrag je Stück wird aus der Zahlung und der damals gehaltenen Stückzahl gerechnet,
    /// Sparplankäufe seither erhöhen also die Prognose. Wertpapiere, die heute nicht mehr im Depot sind, fallen weg.
    /// Korrekturen (negative Dividenden) werden mit der ursprünglichen Zahlung im selben Monat verrechnet.
    /// </summary>
    public static DividendForecast Build(BrokerReport report, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(zone);
        DateOnly Local(DateTimeOffset t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).Date);
        var today = Local(nowUtc);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var windowStart = thisMonth.AddMonths(-12); // die letzten 12 abgeschlossenen Monate

        var payments = new List<ExpectedPayment>();
        foreach (var position in report.Open)
        {
            decimal shares = 0;
            var perMonth = new Dictionary<DateOnly, decimal>();
            foreach (var t in position.Transactions)
            {
                switch (t.Kind)
                {
                    case BrokerKind.Buy or BrokerKind.DeliveryIn:
                        shares += t.Shares;
                        break;
                    case BrokerKind.Sell or BrokerKind.Redemption:
                        shares = Math.Max(0, shares - t.Shares);
                        break;
                    case BrokerKind.Dividend:
                        var day = Local(t.TimeUtc);
                        var month = new DateOnly(day.Year, day.Month, 1);
                        var held = t.Shares > 0 ? t.Shares : shares;
                        if (month >= windowStart && month < thisMonth && held > 0)
                        {
                            perMonth[month] = perMonth.GetValueOrDefault(month) + t.Amount / held;
                        }

                        break;
                }
            }

            foreach (var (month, perShare) in perMonth.Where(p => p.Value > 0))
            {
                // Jede Zahlung wiederholt sich genau ein Jahr später (landet damit im laufenden Monat bis in 11 Monaten).
                var next = month.AddMonths(12);

                payments.Add(new ExpectedPayment(position.Profile.Symbol, position.Profile.Name, next.Year, next.Month, decimal.Round(perShare * position.Shares, 2), perShare));
            }
        }

        var months = Enumerable.Range(0, 12)
            .Select(i => thisMonth.AddMonths(i))
            .Select(m =>
            {
                var list = payments.Where(p => p.Year == m.Year && p.Month == m.Month).OrderByDescending(p => p.Amount).ToList();
                return new ForecastMonth(m.Year, m.Month, list.Sum(p => p.Amount), list);
            })
            .ToList();
        return new DividendForecast(months, months.Sum(m => m.Amount));
    }
}

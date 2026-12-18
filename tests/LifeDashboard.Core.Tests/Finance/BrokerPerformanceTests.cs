using FluentAssertions;
using LifeDashboard.Core.Finance.Broker;
using Xunit;

namespace LifeDashboard.Core.Tests.Finance;

public sealed class BrokerPerformanceTests
{
    private static readonly DateTimeOffset Start = new(2025, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private static BrokerTransaction Tx(string key, DateTimeOffset time, BrokerKind kind, decimal amount, decimal shares = 0, string? symbol = "IE00BK5BQT80", decimal fee = 0)
        => new(key, time, kind, "X", "X", symbol, "All-World ETF", shares, null, amount, fee, 0, "EUR");

    [Fact]
    public void Xirr_of_a_single_year_doubling_is_100_percent()
    {
        var rate = BrokerPerformance.Xirr([(Start, -1000m), (Start.AddDays(365.25), 2000m)]);

        rate.Should().BeApproximately(1.0, 0.0001);
    }

    [Fact]
    public void Xirr_is_null_without_both_directions()
        => BrokerPerformance.Xirr([(Start, -1000m), (Start.AddDays(30), -1000m)]).Should().BeNull();

    [Fact]
    public void Performance_counts_dividends_and_values_open_positions_at_todays_price()
    {
        BrokerTransaction[] txs =
        [
            Tx("a", Start, BrokerKind.Buy, -1000m, 10, fee: -1m),
            Tx("b", Start.AddMonths(6), BrokerKind.Dividend, 20m),
            Tx("c", Start.AddMonths(1), BrokerKind.Deposit, 5000m, symbol: null),
        ];
        var now = Start.AddYears(1);
        var report = BrokerReport.Build(txs, new Dictionary<string, InstrumentSettings>(), new Dictionary<string, decimal> { ["IE00BK5BQT80"] = 110m }, now, TimeZoneInfo.Utc);

        var perf = BrokerPerformance.Build(report, txs, now, TimeZoneInfo.Utc);

        // Wert 1100 + Dividende 20 − Kauf 1001 = 119.
        perf.TotalReturn.Should().Be(119m);
        perf.TotalReturnPercent.Should().BeApproximately(11.888m, 0.01m);
        perf.AnnualReturnPercent.Should().BeInRange(11.5, 12.5);
        perf.TrailingIncome.Should().Be(20m);
        perf.YieldOnCostPercent.Should().BeApproximately(1.998m, 0.01m);
    }

    [Fact]
    public void History_has_every_month_with_cumulative_net_investment()
    {
        BrokerTransaction[] txs =
        [
            Tx("a", Start, BrokerKind.Buy, -100m, 1),
            Tx("b", Start.AddMonths(2), BrokerKind.Buy, -100m, 1),
            Tx("c", Start.AddMonths(3), BrokerKind.Sell, 50m, 0.5m),
            Tx("d", Start.AddMonths(3), BrokerKind.Dividend, 3m),
        ];
        var now = Start.AddMonths(4);
        var report = BrokerReport.Build(txs, new Dictionary<string, InstrumentSettings>(), new Dictionary<string, decimal>(), now, TimeZoneInfo.Utc);

        var history = BrokerPerformance.Build(report, txs, now, TimeZoneInfo.Utc).History;

        history.Should().HaveCount(5);
        history.Select(h => h.NetInvested).Should().Equal(100m, 0m, 100m, -50m, 0m);
        history[^1].CumulativeInvested.Should().Be(150m);
        history[^1].CumulativeIncome.Should().Be(3m);
    }
}

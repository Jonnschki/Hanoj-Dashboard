using FluentAssertions;
using LifeDashboard.Core.Finance.Broker;
using Xunit;

namespace LifeDashboard.Core.Tests.Finance;

public sealed class DividendForecastTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static BrokerTransaction Tx(string key, DateTimeOffset time, BrokerKind kind, decimal amount, decimal shares, string symbol = "US0378331005")
        => new(key, time, kind, "X", "X", symbol, symbol == "US0378331005" ? "Apple Inc." : "Allianz SE", shares, null, amount, 0, 0, "EUR");

    private static DividendForecast Forecast(params BrokerTransaction[] txs)
    {
        var report = BrokerReport.Build(txs, new Dictionary<string, InstrumentSettings>(), new Dictionary<string, decimal>(), Now, TimeZoneInfo.Utc);
        return DividendForecast.Build(report, Now, TimeZoneInfo.Utc);
    }

    [Fact]
    public void Payments_of_the_last_year_repeat_with_todays_share_count()
    {
        var forecast = Forecast(
            Tx("a", new(2025, 1, 10, 0, 0, 0, TimeSpan.Zero), BrokerKind.Buy, -1000m, 10),
            Tx("b", new(2026, 2, 12, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 2.50m, 0),   // 0,25 je Stück bei 10 Stück
            Tx("c", new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), BrokerKind.Buy, -1000m, 10),       // jetzt 20 Stück
            Tx("d", new(2026, 5, 14, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 5.00m, 20));

        forecast.Months.Should().HaveCount(12);
        forecast.Months[0].Month.Should().Be(12);
        forecast.Months.Single(m => m.Year == 2027 && m.Month == 2).Amount.Should().Be(5.00m);
        forecast.Months.Single(m => m.Year == 2027 && m.Month == 5).Amount.Should().Be(5.00m);
        forecast.Total.Should().Be(10.00m);
    }

    [Fact]
    public void Old_payments_and_sold_positions_are_ignored_and_corrections_net_out()
    {
        var forecast = Forecast(
            Tx("a", new(2024, 1, 10, 0, 0, 0, TimeSpan.Zero), BrokerKind.Buy, -1000m, 10),
            Tx("b", new(2025, 6, 12, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 9.99m, 10),  // älter als 12 Monate
            Tx("c", new(2026, 4, 2, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 3.00m, 10),
            Tx("d", new(2026, 4, 9, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, -3.00m, 10),  // Korrektur
            Tx("e", new(2026, 4, 9, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 2.80m, 10),
            Tx("f", new(2025, 1, 10, 0, 0, 0, TimeSpan.Zero), BrokerKind.Buy, -500m, 5, "DE0008404005"),
            Tx("g", new(2026, 5, 8, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 64m, 5, "DE0008404005"),
            Tx("h", new(2026, 6, 8, 0, 0, 0, TimeSpan.Zero), BrokerKind.Sell, 600m, 5, "DE0008404005"));

        forecast.Total.Should().Be(2.80m);
        forecast.Months.Single(m => m.Month == 4).Payments.Should().ContainSingle().Which.Name.Should().Be("Apple Inc.");
    }

    [Fact]
    public void A_payment_in_this_month_last_year_is_expected_this_month()
    {
        var forecast = Forecast(
            Tx("a", new(2025, 1, 10, 0, 0, 0, TimeSpan.Zero), BrokerKind.Buy, -1000m, 10),
            Tx("b", new(2025, 12, 20, 0, 0, 0, TimeSpan.Zero), BrokerKind.Dividend, 4m, 10));

        forecast.Months[0].Amount.Should().Be(4m);
    }
}

using FluentAssertions;
using LifeDashboard.Core.Finance.Broker;
using Xunit;

namespace LifeDashboard.Core.Tests.Finance;

public sealed class TradeRepublicTests
{
    private const string Header = "\"datetime\",\"date\",\"account_type\",\"category\",\"type\",\"asset_class\",\"name\",\"symbol\",\"shares\",\"price\",\"amount\",\"fee\",\"tax\",\"currency\",\"original_amount\",\"original_currency\",\"fx_rate\",\"description\",\"transaction_id\"";

    private static string Row(string time, string category, string type, string name, string symbol, string shares, string price, string amount, string fee, string tax, string id, string assetClass = "", string originalAmount = "", string originalCurrency = "", string fx = "")
        => $"\"{time}\",\"{time[..10]}\",\"DEFAULT\",\"{category}\",\"{type}\",\"{assetClass}\",\"{name}\",\"{symbol}\",\"{shares}\",\"{price}\",\"{amount}\",\"{fee}\",\"{tax}\",\"EUR\",\"{originalAmount}\",\"{originalCurrency}\",\"{fx}\",\"\",\"{id}\"";

    private static readonly string[] Rows =
    [
        Row("2026-01-05T09:00:00.000Z", "CASH", "CUSTOMER_INBOUND", "", "", "", "", "5000.00", "", "", "00000000-0000-0000-0000-000000000001"),
        Row("2026-01-06T10:00:00.000Z", "TRADING", "BUY", "Apple Inc.", "US0378331005", "10", "150.00", "-1500.00", "-1.00", "", "00000000-0000-0000-0000-000000000002"),
        Row("2026-01-07T10:00:00.000Z", "TRADING", "BUY", "iShares Core MSCI World UCITS ETF", "IE00B4L5Y983", "20", "100.00", "-2000.00", "-1.00", "", "00000000-0000-0000-0000-000000000003"),
        Row("2026-02-10T10:00:00.000Z", "TRADING", "BUY", "Apple Inc.", "US0378331005", "10", "170.00", "-1700.00", "-1.00", "", "00000000-0000-0000-0000-000000000004"),
        Row("2026-03-01T10:00:00.000Z", "TRADING", "SELL", "Apple Inc.", "US0378331005", "5", "200.00", "1000.00", "-1.00", "-20.00", "00000000-0000-0000-0000-000000000005"),
        Row("2026-03-15T10:00:00.000Z", "CASH", "DIVIDEND", "Apple Inc.", "US0378331005", "15", "", "4.88", "", "-0.73", "00000000-0000-0000-0000-000000000006", originalAmount: "4.54", originalCurrency: "USD", fx: "1.0759"),
        Row("2026-04-01T00:00:00.000Z", "CASH", "INTEREST_PAYMENT", "", "", "", "", "6.12", "", "-1.50", "00000000-0000-0000-0000-000000000007"),
        Row("2026-04-02T12:00:00.000Z", "CASH", "CARD_TRANSACTION", "", "", "", "", "-53.06", "", "", "00000000-0000-0000-0000-000000000008"),
        Row("2026-04-03T12:00:00.000Z", "TRADING", "BUY", "Bitcoin", "BTC", "0.01", "60000.00", "-600.00", "-1.00", "", "00000000-0000-0000-0000-000000000009", assetClass: "CRYPTO"),
        Row("2026-04-04T12:00:00.000Z", "CORPORATE_ACTION", "SPIN_OFF", "Irgendwas AG", "DE0001234567", "1", "", "", "", "", "00000000-0000-0000-0000-000000000010"),
    ];

    private static string Csv(params string[] rows) => string.Join("\n", [Header, .. rows]) + "\n";

    private static BrokerReport Report(IEnumerable<BrokerTransaction> transactions, Dictionary<string, decimal>? prices = null, Dictionary<string, InstrumentSettings>? settings = null)
        => BrokerReport.Build(transactions, settings ?? [], prices ?? [], new DateTimeOffset(2026, 4, 30, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);

    [Fact]
    public void Parsing_reads_all_rows_with_signed_amounts_and_kinds()
    {
        var file = TradeRepublicCsv.Parse(Csv(Rows)).Value;

        file.Transactions.Should().HaveCount(10);
        file.Transactions.Select(t => t.Kind).Should().Equal(
            BrokerKind.Deposit, BrokerKind.Buy, BrokerKind.Buy, BrokerKind.Buy, BrokerKind.Sell,
            BrokerKind.Dividend, BrokerKind.Interest, BrokerKind.Card, BrokerKind.Buy, BrokerKind.Other);
        var buy = file.Transactions[1];
        buy.Symbol.Should().Be("US0378331005");
        buy.Shares.Should().Be(10);
        buy.Amount.Should().Be(-1500m);
        buy.Fee.Should().Be(-1m);
        buy.TimeUtc.Should().Be(new DateTimeOffset(2026, 1, 6, 10, 0, 0, TimeSpan.Zero));
        buy.Key.Should().Be("id:00000000-0000-0000-0000-000000000002");
        file.Transactions[5].OriginalCurrency.Should().Be("USD");
        file.Warnings.Should().ContainSingle().Which.Should().Contain("SPIN_OFF");
    }

    [Fact]
    public void Parsing_accepts_semicolons_and_any_column_order()
    {
        var csv = "type;currency;amount;category;datetime;symbol;shares\nDIVIDEND;EUR;12.50;CASH;2026-05-01T08:00:00Z;DE0007164600;3\n";

        var t = TradeRepublicCsv.Parse(csv).Value.Transactions.Single();

        t.Kind.Should().Be(BrokerKind.Dividend);
        t.Amount.Should().Be(12.5m);
        t.Key.Should().StartWith("fp:");
    }

    [Fact]
    public void Parsing_rejects_other_files_with_a_clear_message()
    {
        var result = TradeRepublicCsv.Parse("Buchungsdatum;Betrag;Text\n01.01.2026;-5,00;Kaffee\n");

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("Trade-Republic");
    }

    [Fact]
    public void Rows_without_id_get_a_stable_fingerprint_and_identical_rows_stay_separate()
    {
        var csv = "datetime,category,type,amount,currency\n2026-05-01T08:00:00Z,CASH,INTEREST_PAYMENT,1.00,EUR\n2026-05-01T08:00:00Z,CASH,INTEREST_PAYMENT,1.00,EUR\n";

        var first = TradeRepublicCsv.Parse(csv).Value.Transactions;
        var again = TradeRepublicCsv.Parse(csv).Value.Transactions;

        first.Select(t => t.Key).Should().OnlyHaveUniqueItems();
        again.Select(t => t.Key).Should().Equal(first.Select(t => t.Key));
    }

    [Fact]
    public void Uploading_a_later_overlapping_export_only_adds_the_new_rows()
    {
        var march = TradeRepublicCsv.Parse(Csv(Rows[..5])).Value.Transactions;
        var known = march.Select(t => t.Key).ToHashSet();

        var april = TradeRepublicCsv.Parse(Csv(Rows)).Value.Transactions;
        var check = BrokerImportCheck.Compare(april, known);

        check.AlreadyKnown.Should().HaveCount(5);
        check.New.Should().HaveCount(5);
        check.New.Select(t => t.Kind).Should().Contain(BrokerKind.Dividend);
        check.Range!.Value.To.Should().Be(new DateTimeOffset(2026, 4, 4, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Positions_use_average_cost_and_realize_gains_on_sale()
    {
        var report = Report(TradeRepublicCsv.Parse(Csv(Rows)).Value.Transactions);

        var apple = report.Open.Single(p => p.Profile.Symbol == "US0378331005");
        apple.Shares.Should().Be(15);

        // Einstand 1500+1 + 1700+1 = 3202 für 20 Stück → 160,10 je Stück; 5 verkauft → 800,50 raus.
        apple.Cost.Should().Be(2401.5m);
        apple.Realized.Should().Be(1000m - 1m - 800.5m);
        apple.Dividends.Should().Be(4.88m);
        apple.Price.Should().Be(200m);
        apple.PriceSource.Should().Be(PriceSource.LastTrade);

        report.Dividends.Should().Be(4.88m);
        report.Interest.Should().Be(6.12m);
        report.Taxes.Should().Be(-20m - 0.73m - 1.5m);
        report.Fees.Should().Be(-5m);
        report.CardSpending.Should().Be(-53.06m);
        report.Deposits.Should().Be(5000m);
        report.Unassigned.Should().Be(1);
    }

    [Fact]
    public void Allocation_groups_etfs_and_crypto_and_uses_isin_country_for_stocks()
    {
        var prices = new Dictionary<string, decimal> { ["US0378331005"] = 200m, ["IE00B4L5Y983"] = 100m, ["BTC"] = 50000m };

        var report = Report(TradeRepublicCsv.Parse(Csv(Rows)).Value.Transactions, prices);

        // Apple 15×200 = 3000, ETF 20×100 = 2000, BTC 0,01×50000 = 500 → 5500.
        report.Value.Should().Be(5500m);
        report.ByCountry.Select(s => s.Label).Should().Equal("USA", "ETF", "Krypto");
        report.ByCountry[0].Percent.Should().BeApproximately(54.545m, 0.01m);
        report.ByCurrency.Select(s => s.Label).Should().Equal("USD", "ETF", "Krypto");
        report.ByKind.Select(s => s.Label).Should().Equal("Aktie", "ETF", "Krypto");
    }

    [Fact]
    public void Own_settings_override_the_detected_country_and_currency()
    {
        var settings = new Dictionary<string, InstrumentSettings> { ["US0378331005"] = new("US0378331005", Country: "Irland", Currency: "EUR") };

        var report = Report(TradeRepublicCsv.Parse(Csv(Rows)).Value.Transactions, settings: settings);

        var apple = report.Open.Single(p => p.Profile.Symbol == "US0378331005");
        apple.Profile.Country.Should().Be("Irland");
        apple.Profile.Currency.Should().Be("EUR");
    }

    [Fact]
    public void Income_is_grouped_by_year_and_last_twelve_months()
    {
        var report = Report(TradeRepublicCsv.Parse(Csv(Rows)).Value.Transactions);

        report.ByYear.Should().ContainSingle().Which.Total.Should().Be(11m);
        report.ByMonth.Should().HaveCount(12);
        report.ByMonth[^1].Month.Should().Be(4);
        report.ByMonth[^1].Interest.Should().Be(6.12m);
        report.ByMonth[^2].Dividends.Should().Be(4.88m);
    }

    [Theory]
    [InlineData("US0378331005", "Apple Inc.", "", InstrumentKind.Stock)]
    [InlineData("IE00BK5BQT80", "Vanguard FTSE All-World UCITS ETF", "", InstrumentKind.Etf)]
    [InlineData("LU0274208692", "Xtrackers MSCI World Swap", "", InstrumentKind.Etf)]
    [InlineData("ETH", "Ethereum", "CRYPTO", InstrumentKind.Crypto)]
    [InlineData("XS1234567890", "Anleihe 2030", "", InstrumentKind.Bond)]
    public void Instrument_kind_is_detected_from_isin_and_name(string symbol, string name, string assetClass, InstrumentKind expected)
        => InstrumentClassifier.DetectKind(symbol, name, assetClass).Should().Be(expected);
}

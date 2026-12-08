using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Finance;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class FinanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private const string George = """"
        Buchungsdatum;Partnername;Verwendungszweck;Betrag;Währung
        01.12.2026;Arbeitgeber GmbH;Gehalt Dezember;"2.500,00";EUR
        02.12.2026;BILLA DANKT;Einkauf;-45,30;EUR
        02.12.2026;BILLA DANKT;Einkauf;-45,30;EUR
        03.12.2026;"Hausverwaltung ""Muster""";Miete 12/2026;-850,00;EUR
        04.12.2026;Sparkonto;Umbuchung;-200,00;EUR
        05.12.2026;Amazon;Erstattung;12,50;EUR
        kaputt;x;y;z;EUR
        """";

    [Theory]
    [InlineData("-1.234,56", -1234.56)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("−12,30 €", -12.30)]
    [InlineData("(12.30)", -12.30)]
    [InlineData("12,30-", -12.30)]
    [InlineData("+5", 5)]
    [InlineData("1.000", 1000)]
    public void Amounts_in_german_and_english_format(string text, double expected)
    {
        BankCsv.TryAmount(text, out var amount).Should().BeTrue();
        amount.Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12 EURO")]
    public void Invalid_amounts_are_rejected(string text) => BankCsv.TryAmount(text, out _).Should().BeFalse();

    [Theory]
    [InlineData("01.12.2026")]
    [InlineData("1.12.2026")]
    [InlineData("2026-12-01")]
    [InlineData("01/12/2026")]
    [InlineData("20261201")]
    public void Dates_in_common_formats(string text)
    {
        BankCsv.TryDate(text, out var date).Should().BeTrue();
        date.Should().Be(new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void Preview_guesses_delimiter_and_columns_from_header()
    {
        var preview = BankCsv.Preview(George).Value;

        preview.Header.Should().HaveCount(5);
        preview.Rows.Should().HaveCount(5);
        preview.Guess.Delimiter.Should().Be(';');
        preview.Guess.DateColumn.Should().Be(0);
        preview.Guess.AmountColumn.Should().Be(3);
        preview.Guess.TextColumns.Should().Equal(1, 2);
        BankCsv.Preview("nur eine Zeile").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Preview_guesses_columns_without_known_headers()
    {
        var preview = BankCsv.Preview("a,b,c\n2026-12-01,Kaffee beim Bäcker,-3.20\n2026-12-02,Zeitung,-2.50\n").Value;

        preview.Guess.Delimiter.Should().Be(',');
        preview.Guess.DateColumn.Should().Be(0);
        preview.Guess.AmountColumn.Should().Be(2);
        preview.Guess.TextColumns.Should().Equal(1);
    }

    [Fact]
    public void Parse_reads_quotes_categorises_and_gives_stable_ids()
    {
        var mapping = BankCsv.Preview(George).Value.Guess;

        var first = BankCsv.Parse(George, mapping, []);
        var again = BankCsv.Parse(George, mapping, []);

        first.Skipped.Should().Be(1);
        first.Transactions.Should().HaveCount(6);
        first.Transactions.Select(t => t.Id).Should().OnlyHaveUniqueItems("zwei gleiche Einkäufe am selben Tag bleiben zwei");
        again.Transactions.Select(t => t.Id).Should().Equal(first.Transactions.Select(t => t.Id));
        first.Transactions[0].Should().BeEquivalentTo(new { Date = new DateOnly(2026, 12, 1), Amount = 2500m, Text = "Arbeitgeber GmbH · Gehalt Dezember", Category = Categories.Income });
        first.Transactions[1].Category.Should().Be("Lebensmittel");
        first.Transactions[3].Text.Should().Be("Hausverwaltung \"Muster\" · Miete 12/2026");
        first.Transactions[3].Category.Should().Be("Wohnen & Energie");
    }

    [Fact]
    public void Own_rules_win_over_keywords_and_credits_default_to_income()
    {
        Categories.For("BILLA DANKT", -10, [new CategoryRule("billa", "Shopping")]).Should().Be("Shopping");
        Categories.For("Irgendwas", 20, []).Should().Be(Categories.Income);
        Categories.For("Irgendwas", -20, []).Should().Be(Categories.Other);
        Categories.For("Gehaltsvorschuss zurück", -100, []).Should().Be(Categories.Other, "eine Abbuchung ist kein Einkommen");
    }

    [Fact]
    public void Budget_month_sums_income_expenses_and_limits_without_transfers()
    {
        var mapping = BankCsv.Preview(George).Value.Guess;
        var transactions = BankCsv.Parse(George, mapping, [new CategoryRule("sparkonto", Categories.Transfer), new CategoryRule("amazon", "Shopping")]).Transactions;

        var month = BudgetMonth.For(transactions, 2026, 12, [new BudgetLimit("Lebensmittel", 80), new BudgetLimit("Gesundheit", 50)]);

        month.Income.Should().Be(2500m);
        month.Expenses.Should().Be((45.30m * 2) + 850m, "Umbuchung zählt nicht, eine Kategorie mit nur Erstattungen zählt 0");
        month.Balance.Should().Be(2500m - month.Expenses);
        month.Categories.Single(c => c.Category == "Lebensmittel").Should().BeEquivalentTo(new { Spent = 90.60m, Limit = 80m, Over = true, Percent = 113 });
        month.Categories.Single(c => c.Category == "Gesundheit").Should().BeEquivalentTo(new { Spent = 0m, Over = false, Percent = 0 });
        month.Categories.Should().NotContain(c => c.Category == "Shopping", "nur eine Erstattung, kein Limit");
        month.Categories[0].Category.Should().Be("Wohnen & Energie");
        BudgetMonth.For(transactions, 2026, 11, []).Transactions.Should().BeEmpty();
    }

    [Fact]
    public void Holding_validation()
    {
        Holding.Create(" vwce.de ", null, 10, 100, Now).Value.Symbol.Should().Be("VWCE.DE");
        Holding.Create("", null, 1, 1, Now).Error.Code.Should().Be("holding.symbol");
        Holding.Create("A B", null, 1, 1, Now).Error.Code.Should().Be("holding.symbol");
        Holding.Create("AAPL", null, 0, 1, Now).Error.Code.Should().Be("holding.quantity");
        Holding.Create("AAPL", null, 1, -1, Now).Error.Code.Should().Be("holding.price");
    }

    [Fact]
    public void Portfolio_values_positions_and_totals_per_currency()
    {
        var etf = Holding.Create("VWCE.DE", null, 10, 100, Now).Value;
        var apple = Holding.Create("AAPL", null, 2, 150, Now).Value;
        var unknown = Holding.Create("XYZ", null, 1, 1, Now).Value;
        MarketQuote[] quotes =
        [
            new("VWCE.DE", "Vanguard FTSE All-World", 120, 2, 1.7m, "EUR", Now),
            new("aapl", "Apple", 200, -5, -2.4m, "USD", Now),
        ];

        var (positions, totals) = Portfolio.Evaluate([etf, apple, unknown], quotes);

        positions.Select(p => p.Holding.Symbol).Should().Equal("VWCE.DE", "AAPL", "XYZ");
        positions[0].Should().BeEquivalentTo(new { Cost = 1000m, Value = 1200m, Gain = 200m, GainPercent = 20m, DayChange = 20m, Currency = "EUR" });
        positions[2].Value.Should().BeNull();
        totals.Should().HaveCount(2);
        totals.Single(t => t.Currency == "USD").Should().BeEquivalentTo(new { Cost = 300m, Value = 400m, Gain = 100m, DayChange = -10m });
        totals.Single(t => t.Currency == "EUR").DayChangePercent!.Value.Should().BeApproximately(20m / 1180m * 100, 0.0001m);
    }
}

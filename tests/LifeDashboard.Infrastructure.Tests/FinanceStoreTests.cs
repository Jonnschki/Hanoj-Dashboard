using LifeDashboard.Core.Finance;
using LifeDashboard.Infrastructure.Persistence;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class FinanceStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Holdings_keep_exact_decimals()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteFinanceStore(db);
        var holding = Holding.Create("VWCE.DE", "All-World", 12.3456m, 101.07m, Now).Value;

        await store.SaveHoldingAsync(holding);

        (await store.GetHoldingsAsync()).Should().Equal(holding);
        (await store.DeleteHoldingAsync(holding.Id)).Should().BeTrue();
        (await store.GetHoldingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Import_skips_known_transactions_and_keeps_their_category()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteFinanceStore(db);
        BankTransaction[] first =
        [
            new("a", new DateOnly(2026, 11, 30), -45.30m, "BILLA DANKT", "Lebensmittel"),
            new("b", new DateOnly(2026, 12, 2), -9.99m, "Spotify", "Abos & Medien"),
        ];

        (await store.ImportAsync(first)).Should().Be(2);
        await store.SetCategoryAsync("b", "Freizeit & Sport");
        (await store.ImportAsync([first[1] with { Category = "Sonstiges" }, new("c", new DateOnly(2026, 12, 3), 2500m, "Gehalt", Categories.Income)])).Should().Be(1);

        var december = await store.GetTransactionsAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        december.Select(t => t.Id).Should().Equal("c", "b");
        december.Single(t => t.Id == "b").Category.Should().Be("Freizeit & Sport");
        december.Single(t => t.Id == "c").Amount.Should().Be(2500m);
        (await store.GetMonthsAsync()).Should().Equal((2026, 12), (2026, 11));

        (await store.ApplyRuleAsync(new CategoryRule("BILLA", "Shopping"))).Should().Be(1);
        (await store.GetTransactionsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30))).Single().Category.Should().Be("Shopping");

        (await store.ClearTransactionsAsync()).Should().Be(3);
        (await store.GetMonthsAsync()).Should().BeEmpty();
    }
}

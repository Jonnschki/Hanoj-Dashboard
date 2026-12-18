using LifeDashboard.Core.Finance.Broker;
using LifeDashboard.Infrastructure.Persistence;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class BrokerStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private const string Export = """
        "datetime","category","type","name","symbol","shares","price","amount","fee","tax","currency","original_amount","original_currency","fx_rate","transaction_id"
        "2026-11-02T09:00:00.000Z","TRADING","BUY","Apple Inc.","US0378331005","1.2345","180.12","-222.36","-1.00","","EUR","","","","00000000-0000-0000-0000-00000000000a"
        "2026-11-15T09:00:00.000Z","CASH","DIVIDEND","Apple Inc.","US0378331005","1.2345","","0.30","","-0.04","EUR","0.32","USD","0.9375","00000000-0000-0000-0000-00000000000b"
        """;

    [Fact]
    public async Task Importing_the_same_export_twice_stores_each_transaction_once_and_keeps_decimals()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteBrokerStore(db);
        var file = TradeRepublicCsv.Parse(Export).Value.Transactions;

        (await store.ImportAsync("export.csv", file, Now)).Should().Be(2);
        (await store.ImportAsync("export.csv", file, Now.AddDays(21))).Should().Be(0);

        var stored = await store.GetTransactionsAsync();
        stored.Should().BeEquivalentTo(file);
        stored[1].FxRate.Should().Be(0.9375m);
        (await store.GetKeysAsync()).Should().HaveCount(2);
        var imports = await store.GetImportsAsync();
        imports.Select(i => (i.Added, i.Skipped)).Should().Equal((0, 2), (2, 0));
    }

    [Fact]
    public async Task Instrument_settings_are_saved_and_cleared()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteBrokerStore(db);

        await store.SaveInstrumentAsync(new InstrumentSettings("IE00B4L5Y983", InstrumentKind.Etf, Ticker: "eunl.de"));
        (await store.GetInstrumentsAsync())["IE00B4L5Y983"].Should().Be(new InstrumentSettings("IE00B4L5Y983", InstrumentKind.Etf, null, null, "EUNL.DE"));

        await store.SaveInstrumentAsync(new InstrumentSettings("IE00B4L5Y983"));
        (await store.GetInstrumentsAsync()).Should().BeEmpty();

        await store.ImportAsync("a.csv", TradeRepublicCsv.Parse(Export).Value.Transactions, Now);
        (await store.ClearAsync()).Should().Be(2);
        (await store.GetImportsAsync()).Should().BeEmpty();
    }
}

using System.Net;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Finance.Broker;
using LifeDashboard.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LifeDashboard.Web.Tests;

public sealed class DepotPageTests(DashboardFactory factory) : IClassFixture<DashboardFactory>
{
    private const string Export = """
        "datetime","category","type","name","symbol","shares","price","amount","fee","tax","currency","transaction_id"
        "2026-11-02T09:00:00.000Z","CASH","CUSTOMER_INBOUND","","","","","1000.00","","","EUR","00000000-0000-0000-0000-0000000000a1"
        "2026-11-03T09:00:00.000Z","TRADING","BUY","Apple Inc.","US0378331005","2","180.00","-360.00","-1.00","","EUR","00000000-0000-0000-0000-0000000000a2"
        "2026-11-04T09:00:00.000Z","TRADING","BUY","Vanguard FTSE All-World UCITS ETF","IE00BK5BQT80","3","120.00","-360.00","-1.00","","EUR","00000000-0000-0000-0000-0000000000a3"
        "2026-12-01T09:00:00.000Z","CASH","INTEREST_PAYMENT","","","","","2.10","","-0.58","EUR","00000000-0000-0000-0000-0000000000a4"
        """;

    [Fact]
    public async Task Depot_pages_render_the_imported_export_for_the_signed_in_user()
    {
        var services = factory.UserServices();
        var store = services.GetRequiredService<SqliteBrokerStore>();
        var clock = services.GetRequiredService<IClock>();
        await store.ClearAsync();
        var dividend = new BrokerTransaction("id:test-dividend", clock.UtcNow.AddMonths(-6), BrokerKind.Dividend, "CASH", "DIVIDEND", "US0378331005", "Apple Inc.", 2, null, 0.50m, 0, 0, "EUR");
        await store.ImportAsync("export.csv", [.. TradeRepublicCsv.Parse(Export).Value.Transactions, dividend], clock.UtcNow);
        var client = await factory.SignedInClientAsync();

        var depot = await client.GetStringAsync("/finanzen/depot");
        depot.Should().Contain("Apple Inc.").And.Contain("Vanguard FTSE All-World").And.Contain("Verteilung").And.Contain("Rendite p. a.");

        var distribution = await client.GetStringAsync("/finanzen/depot?ansicht=verteilung");
        distribution.Should().Contain("USA").And.Contain("ETF").And.Contain("Länder");

        var income = await client.GetStringAsync("/finanzen/depot?ansicht=ertraege");
        income.Should().Contain("Erwartet").And.Contain("0,50");

        var history = await client.GetStringAsync("/finanzen/depot?ansicht=verlauf");
        history.Should().Contain("Seit Beginn").And.Contain("Angelegt je Monat").And.Contain("Dividendenrendite");

        var detail = await client.GetStringAsync("/finanzen/depot/wertpapier/US0378331005");
        detail.Should().Contain("Ø Kaufkurs").And.Contain("Angaben anpassen");

        (await client.GetStringAsync("/finanzen/depot/import")).Should().Contain("Bisherige Uploads").And.Contain("export.csv");
        (await client.GetStringAsync("/finanzen")).Should().Contain("Trade Republic").And.Contain("finanzen/depot");
        (await factory.Client().GetAsync("/finanzen/depot")).StatusCode.Should().Be(HttpStatusCode.Redirect, "nur mit Login");
    }
}

using LifeDashboard.Core.Finance.Broker;

namespace LifeDashboard.Web.Display;

/// <summary>Texte für das Broker-Depot. Reine Anzeige.</summary>
public static class BrokerDisplay
{
    public static string Kind(BrokerKind kind) => kind switch
    {
        BrokerKind.Buy => "Kauf",
        BrokerKind.Sell => "Verkauf",
        BrokerKind.Redemption => "Rückzahlung",
        BrokerKind.DeliveryIn => "Einbuchung",
        BrokerKind.Dividend => "Dividende",
        BrokerKind.Interest => "Zinsen",
        BrokerKind.Bonus => "Prämie",
        BrokerKind.Deposit => "Einzahlung",
        BrokerKind.Withdrawal => "Auszahlung",
        BrokerKind.Fee => "Gebühr",
        BrokerKind.Tax => "Steuer",
        BrokerKind.Card => "Karte",
        BrokerKind.Cancelled => "Storno",
        _ => "Nicht zugeordnet",
    };

    public static string Source(PriceSource source) => source switch
    {
        PriceSource.Quote => "aktueller Kurs",
        PriceSource.LastTrade => "letzter Orderkurs",
        _ => "zum Einstand",
    };

    public static readonly IReadOnlyList<(InstrumentKind? Value, string Label)> KindChoices =
    [
        (null, "Automatisch"),
        (InstrumentKind.Stock, "Aktie"),
        (InstrumentKind.Etf, "ETF"),
        (InstrumentKind.Bond, "Anleihe"),
        (InstrumentKind.Crypto, "Krypto"),
        (InstrumentKind.Other, "Sonstiges"),
    ];

    /// <summary>Kurzbeschreibung einer Buchung, z. B. "2,5 Stk. à 101,20".</summary>
    public static string Detail(BrokerTransaction t)
    {
        var parts = new List<string>();
        if (t.Shares > 0)
        {
            parts.Add(FinanceDisplay.Number(t.Shares) + " Stk." + (t.Price is { } p ? " à " + FinanceDisplay.Number(p) : string.Empty));
        }

        if (t.Fee != 0)
        {
            parts.Add("Gebühr " + FinanceDisplay.Signed(t.Fee));
        }

        if (t.Tax != 0)
        {
            parts.Add("Steuer " + FinanceDisplay.Signed(t.Tax));
        }

        if (t.OriginalAmount is { } o && t.OriginalCurrency is { } c && c != t.Currency)
        {
            parts.Add(FinanceDisplay.Money(o, c));
        }

        return string.Join(" · ", parts);
    }

    public static string Date(DateTimeOffset utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(utc, zone).ToString("d. MMM yyyy", FinanceDisplay.De);
}

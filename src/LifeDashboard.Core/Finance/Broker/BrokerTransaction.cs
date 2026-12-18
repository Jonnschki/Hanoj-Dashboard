namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Was eine Buchung aus dem Broker-Export bedeutet. Wird als Text gespeichert, Namen also nicht ändern.</summary>
public enum BrokerKind
{
    /// <summary>Kauf (auch Sparplan, Saveback-Kauf, Round-up).</summary>
    Buy,

    /// <summary>Verkauf.</summary>
    Sell,

    /// <summary>Rückzahlung/Tilgung (wie ein Verkauf).</summary>
    Redemption,

    /// <summary>Einbuchung von Stücken ohne Zahlung (Depotübertrag, Staking, Gratisaktie).</summary>
    DeliveryIn,

    /// <summary>Dividende/Ausschüttung (negativ = Korrektur).</summary>
    Dividend,

    /// <summary>Zinsen (Konto, Anleihe-Kupon).</summary>
    Interest,

    /// <summary>Prämien: Saveback, Bonus, Empfehlung, Aktiengeschenk in bar.</summary>
    Bonus,

    /// <summary>Einzahlung aufs Verrechnungskonto.</summary>
    Deposit,

    /// <summary>Auszahlung vom Verrechnungskonto.</summary>
    Withdrawal,

    /// <summary>Gebühr ohne Wertpapier.</summary>
    Fee,

    /// <summary>Steuerbuchung ohne Wertpapier (Vorabpauschale, Steueroptimierung).</summary>
    Tax,

    /// <summary>Kartenzahlung (zählt nicht zur Anlage).</summary>
    Card,

    /// <summary>Storno einer Order (ändert keine Stücke).</summary>
    Cancelled,

    /// <summary>Nicht zugeordnet (Kapitalmaßnahme o. Ä.) – wird angezeigt, aber nicht verrechnet.</summary>
    Other,
}

/// <summary>
/// Eine Zeile aus dem Transaktionsexport des Brokers. Beträge in der Kontowährung (meist EUR) mit Vorzeichen:
/// Abflüsse negativ. Kassenwirkung = <see cref="Amount"/> + <see cref="Fee"/> + <see cref="Tax"/>.
/// </summary>
public sealed record BrokerTransaction(
    string Key,
    DateTimeOffset TimeUtc,
    BrokerKind Kind,
    string Category,
    string Type,
    string? Symbol,
    string? Name,
    decimal Shares,
    decimal? Price,
    decimal Amount,
    decimal Fee,
    decimal Tax,
    string Currency)
{
    /// <summary>Anlageklasse laut Export (z. B. "CRYPTO"), sonst null.</summary>
    public string? AssetClass { get; init; }

    public decimal? OriginalAmount { get; init; }

    /// <summary>Ursprüngliche Währung (z. B. USD bei US-Dividenden).</summary>
    public string? OriginalCurrency { get; init; }

    public decimal? FxRate { get; init; }

    public string? Description { get; init; }

    /// <summary>Veränderung des Kontostands durch diese Buchung.</summary>
    public decimal CashEffect => Amount + Fee + Tax;

    /// <summary>Zählt zur Geldanlage (Kartenzahlungen und Stornos nicht).</summary>
    public bool IsInvestment => Kind is not (BrokerKind.Card or BrokerKind.Cancelled);
}

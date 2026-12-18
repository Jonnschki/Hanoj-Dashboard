namespace LifeDashboard.Core.Finance.Broker;

/// <summary>Art eines Wertpapiers für die Auswertung. Wird als Text gespeichert, Namen also nicht ändern.</summary>
public enum InstrumentKind
{
    Stock,
    Etf,
    Bond,
    Crypto,
    Other,
}

/// <summary>
/// Eigene Angaben zu einem Wertpapier (alle optional): Art, Land und Währung überschreiben die Erkennung,
/// der Ticker (Yahoo-Schreibweise, in Euro, z. B. "VWCE.DE") liefert einen aktuellen Kurs.
/// </summary>
public sealed record InstrumentSettings(string Symbol, InstrumentKind? Kind = null, string? Country = null, string? Currency = null, string? Ticker = null);

/// <summary>Was die Auswertung über ein Wertpapier annimmt.</summary>
public sealed record InstrumentProfile(string Symbol, string Name, InstrumentKind Kind, string Country, string Currency, bool Guessed);

/// <summary>
/// Erkennt Art, Land und Währung eines Wertpapiers aus ISIN, Name und Export-Angaben. ETFs werden nicht
/// aufgeschlüsselt (Land und Währung „ETF“), Krypto heißt „Krypto“. Eigene Angaben gehen immer vor.
/// </summary>
public static class InstrumentClassifier
{
    public const string EtfBucket = "ETF";
    public const string CryptoBucket = "Krypto";

    private static readonly string[] EtfWords = ["ETF", "UCITS", "ISHARES", "VANGUARD", "XTRACKERS", "AMUNDI", "SPDR", "LYXOR", "INVESCO", "WISDOMTREE", "VANECK", "ETC", "INDEX FUND", "MSCI", "S&P 500", "FTSE ALL"];

    private static readonly Dictionary<string, (string Name, string Currency)> Countries = new(StringComparer.Ordinal)
    {
        ["US"] = ("USA", "USD"), ["DE"] = ("Deutschland", "EUR"), ["AT"] = ("Österreich", "EUR"), ["FR"] = ("Frankreich", "EUR"),
        ["NL"] = ("Niederlande", "EUR"), ["IE"] = ("Irland", "EUR"), ["LU"] = ("Luxemburg", "EUR"), ["IT"] = ("Italien", "EUR"),
        ["ES"] = ("Spanien", "EUR"), ["BE"] = ("Belgien", "EUR"), ["FI"] = ("Finnland", "EUR"), ["PT"] = ("Portugal", "EUR"),
        ["GR"] = ("Griechenland", "EUR"), ["CH"] = ("Schweiz", "CHF"), ["GB"] = ("Großbritannien", "GBP"), ["JE"] = ("Jersey", "GBP"),
        ["DK"] = ("Dänemark", "DKK"), ["SE"] = ("Schweden", "SEK"), ["NO"] = ("Norwegen", "NOK"), ["PL"] = ("Polen", "PLN"),
        ["JP"] = ("Japan", "JPY"), ["CN"] = ("China", "CNY"), ["HK"] = ("Hongkong", "HKD"), ["TW"] = ("Taiwan", "TWD"),
        ["KR"] = ("Südkorea", "KRW"), ["IN"] = ("Indien", "INR"), ["AU"] = ("Australien", "AUD"), ["CA"] = ("Kanada", "CAD"),
        ["BR"] = ("Brasilien", "BRL"), ["KY"] = ("Kaimaninseln", "USD"), ["BM"] = ("Bermuda", "USD"), ["IL"] = ("Israel", "USD"),
        ["SG"] = ("Singapur", "SGD"), ["ZA"] = ("Südafrika", "ZAR"), ["MX"] = ("Mexiko", "MXN"), ["XS"] = ("International", "EUR"),
    };

    public static InstrumentProfile Profile(string symbol, IEnumerable<BrokerTransaction> transactions, InstrumentSettings? settings)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var rows = transactions.ToList();
        var name = rows.Select(t => t.Name).LastOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? symbol;
        var assetClass = rows.Select(t => t.AssetClass).FirstOrDefault(a => a is not null) ?? string.Empty;
        var detected = DetectKind(symbol, name, assetClass);
        var kind = settings?.Kind ?? detected;

        string country;
        string currency;
        switch (kind)
        {
            case InstrumentKind.Etf:
                (country, currency) = (EtfBucket, EtfBucket);
                break;
            case InstrumentKind.Crypto:
                (country, currency) = (CryptoBucket, CryptoBucket);
                break;
            default:
                var code = IsIsin(symbol) ? symbol[..2] : string.Empty;
                var known = Countries.GetValueOrDefault(code);
                country = known.Name ?? (code.Length == 2 ? code : "Unbekannt");

                // Dividenden in Fremdwährung verraten die Handelswährung am besten.
                currency = rows.Where(t => t.OriginalCurrency is { Length: 3 } c && c != t.Currency).Select(t => t.OriginalCurrency!).FirstOrDefault()
                    ?? known.Currency ?? "Unbekannt";
                break;
        }

        var guessed = settings?.Kind is null || ((kind is InstrumentKind.Stock or InstrumentKind.Bond or InstrumentKind.Other) && (settings?.Country is null || settings.Currency is null));
        return new InstrumentProfile(
            symbol,
            name,
            kind,
            string.IsNullOrWhiteSpace(settings?.Country) ? country : settings.Country.Trim(),
            string.IsNullOrWhiteSpace(settings?.Currency) ? currency : settings.Currency.Trim().ToUpperInvariant(),
            guessed);
    }

    public static InstrumentKind DetectKind(string symbol, string? name, string? assetClass)
    {
        var a = (assetClass ?? string.Empty).ToUpperInvariant();
        var n = $" {(name ?? string.Empty).ToUpperInvariant()} ";
        // Wertpapiere haben bei Trade Republic eine ISIN, Krypto ein Kürzel (BTC, ETH).
        if (a.Contains("CRYPTO", StringComparison.Ordinal) || !IsIsin(symbol) && symbol.Length is > 1 and <= 6 && symbol.All(char.IsAsciiLetterOrDigit))
        {
            return InstrumentKind.Crypto;
        }

        if (a.Contains("FUND", StringComparison.Ordinal) || a.Contains("ETF", StringComparison.Ordinal) || a.Contains("ETP", StringComparison.Ordinal)
            || EtfWords.Any(w => n.Contains(w, StringComparison.Ordinal)))
        {
            return InstrumentKind.Etf;
        }

        if (a.Contains("BOND", StringComparison.Ordinal) || n.Contains(" ANLEIHE", StringComparison.Ordinal) || n.Contains(" BOND", StringComparison.Ordinal)
            || symbol.StartsWith("XS", StringComparison.Ordinal))
        {
            return InstrumentKind.Bond;
        }

        return IsIsin(symbol) ? InstrumentKind.Stock : InstrumentKind.Other;
    }

    /// <summary>12 Zeichen, zwei Buchstaben Länderkennung, Prüfziffer am Ende.</summary>
    public static bool IsIsin(string? symbol)
        => symbol is { Length: 12 } s && char.IsAsciiLetterUpper(s[0]) && char.IsAsciiLetterUpper(s[1]) && s.All(char.IsAsciiLetterOrDigit) && char.IsAsciiDigit(s[11]);

    public static string KindLabel(InstrumentKind kind) => kind switch
    {
        InstrumentKind.Stock => "Aktie",
        InstrumentKind.Etf => "ETF",
        InstrumentKind.Bond => "Anleihe",
        InstrumentKind.Crypto => "Krypto",
        _ => "Sonstiges",
    };
}

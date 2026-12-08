using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.Finance;

/// <summary>Eine Position im Depot: Symbol (wie in der Watchlist, z. B. "VWCE.DE"), Stückzahl, Einstandspreis je Stück.</summary>
public sealed record Holding(string Id, string Symbol, string? Name, decimal Quantity, decimal BuyPrice, DateTimeOffset CreatedUtc)
{
    public const int MaxSymbolLength = 20;

    public static Result<Holding> Create(string? symbol, string? name, decimal quantity, decimal buyPrice, DateTimeOffset nowUtc)
    {
        var s = (symbol ?? string.Empty).Trim().ToUpperInvariant();
        if (s.Length is 0 or > MaxSymbolLength || s.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return Result<Holding>.Failure(new Error("holding.symbol", "Bitte ein Symbol ohne Leerzeichen angeben (z. B. AAPL oder VWCE.DE)."));
        }

        if (quantity <= 0 || quantity > 1_000_000_000m)
        {
            return Result<Holding>.Failure(new Error("holding.quantity", "Die Stückzahl muss größer als 0 sein."));
        }

        if (buyPrice < 0 || buyPrice > 1_000_000_000m)
        {
            return Result<Holding>.Failure(new Error("holding.price", "Der Einstandspreis darf nicht negativ sein."));
        }

        var label = string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(name.Trim().Length, 60)];
        return Result<Holding>.Success(new Holding(Guid.NewGuid().ToString("N"), s, label, quantity, buyPrice, nowUtc));
    }
}

/// <summary>Position mit aktuellem Kurs.</summary>
public sealed record HoldingValue(Holding Holding, MarketQuote? Quote)
{
    public decimal Cost => Holding.Quantity * Holding.BuyPrice;

    public decimal? Value => Quote is null ? null : Holding.Quantity * Quote.Price;

    public decimal? Gain => Value - Cost;

    public decimal? GainPercent => Cost > 0 && Gain is { } g ? g / Cost * 100 : null;

    /// <summary>Veränderung seit gestern (Stückzahl × Tagesveränderung).</summary>
    public decimal? DayChange => Quote is null ? null : Holding.Quantity * Quote.Change;

    public string Currency => Quote?.Currency ?? string.Empty;
}

/// <summary>Summe je Währung (ohne Umrechnung, damit keine Wechselkurse geraten werden).</summary>
public sealed record PortfolioTotal(string Currency, decimal Cost, decimal Value, decimal DayChange)
{
    public decimal Gain => Value - Cost;

    public decimal? GainPercent => Cost > 0 ? Gain / Cost * 100 : null;

    public decimal? DayChangePercent => Value - DayChange is > 0 and var before ? DayChange / before * 100 : null;
}

public static class Portfolio
{
    /// <summary>Positionen mit Kurs (Symbol ohne Kurs: Wert unbekannt) und Summen je Währung.</summary>
    public static (IReadOnlyList<HoldingValue> Positions, IReadOnlyList<PortfolioTotal> Totals) Evaluate(IEnumerable<Holding> holdings, IEnumerable<MarketQuote> quotes)
    {
        ArgumentNullException.ThrowIfNull(holdings);
        ArgumentNullException.ThrowIfNull(quotes);
        var bySymbol = quotes.GroupBy(q => q.Symbol, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var positions = holdings
            .Select(h => new HoldingValue(h, bySymbol.GetValueOrDefault(h.Symbol)))
            .OrderByDescending(p => p.Value ?? 0)
            .ThenBy(p => p.Holding.Symbol, StringComparer.Ordinal)
            .ToList();
        var totals = positions
            .Where(p => p.Quote is not null)
            .GroupBy(p => p.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PortfolioTotal(g.Key, g.Sum(p => p.Cost), g.Sum(p => p.Value!.Value), g.Sum(p => p.DayChange!.Value)))
            .OrderByDescending(t => t.Value)
            .ToList();
        return (positions, totals);
    }
}

using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Finance.Broker;
using LifeDashboard.Infrastructure.Persistence;

namespace LifeDashboard.Web.Services;

/// <summary>Auswertung des Broker-Depots samt Kurs-Hinweis für die Anzeige.</summary>
public sealed record BrokerOverview(BrokerReport Report, BrokerPerformance Performance, DividendForecast Forecast, IReadOnlyList<BrokerTransaction> Transactions, string? QuoteNote);

/// <summary>
/// Lädt Buchungen und eigene Angaben und holt für Wertpapiere mit hinterlegtem Ticker aktuelle Kurse.
/// Nur Kurse in EUR werden verwendet (keine Wechselkurse raten), sonst zählt der letzte Orderkurs.
/// </summary>
public static class BrokerReports
{
    public static async Task<BrokerOverview> LoadAsync(SqliteBrokerStore store, IMarketDataProvider markets, IClock clock, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(markets);
        ArgumentNullException.ThrowIfNull(clock);
        var transactions = await store.GetTransactionsAsync();
        var settings = await store.GetInstrumentsAsync();
        var tickers = settings.Values.Where(s => !string.IsNullOrWhiteSpace(s.Ticker)).ToDictionary(s => s.Ticker!, s => s.Symbol, StringComparer.OrdinalIgnoreCase);

        var prices = new Dictionary<string, decimal>(StringComparer.Ordinal);
        string? note = null;
        if (tickers.Count > 0)
        {
            var quotes = await markets.GetQuotesAsync(tickers.Keys.ToList(), cancellationToken);
            if (quotes.IsFailure)
            {
                note = $"Kurse nicht verfügbar ({quotes.Error.Message}), bewertet mit dem letzten Orderkurs.";
            }
            else
            {
                foreach (var q in quotes.Value)
                {
                    if (tickers.TryGetValue(q.Symbol, out var symbol) && string.Equals(q.Currency, "EUR", StringComparison.OrdinalIgnoreCase))
                    {
                        prices[symbol] = q.Price;
                    }
                }

                var skipped = quotes.Value.Count(q => !string.Equals(q.Currency, "EUR", StringComparison.OrdinalIgnoreCase));
                note = skipped > 0 ? $"{skipped} Ticker liefern keinen Euro-Kurs (z. B. US-Börse) – bitte einen Euro-Handelsplatz wählen, etwa .DE." : null;
            }
        }

        var report = BrokerReport.Build(transactions, settings, prices, clock.UtcNow, clock.LocalTimeZone);
        return new BrokerOverview(report, BrokerPerformance.Build(report, transactions, clock.UtcNow, clock.LocalTimeZone),
            DividendForecast.Build(report, clock.UtcNow, clock.LocalTimeZone), transactions, note);
    }
}

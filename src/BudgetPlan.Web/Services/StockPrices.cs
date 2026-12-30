using System.Globalization;
using System.Text.Json;

namespace BudgetPlan.Web.Services;

public interface IStockPriceProvider
{
    bool IsConfigured { get; }
    /// <summary>Returns null when the price cannot be obtained.</summary>
    Task<decimal?> GetPrice(string symbol, CancellationToken ct = default);
}

/// <summary>Alpha Vantage GLOBAL_QUOTE. Only the ticker symbol and the server's API key are sent.</summary>
public class AlphaVantagePriceProvider(HttpClient http, IConfiguration config, ILogger<AlphaVantagePriceProvider> logger)
    : IStockPriceProvider
{
    private string? ApiKey => config["StockPrices:ApiKey"];

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public async Task<decimal?> GetPrice(string symbol, CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        try
        {
            var url = $"https://www.alphavantage.co/query?function=GLOBAL_QUOTE&symbol={Uri.EscapeDataString(symbol)}&apikey={Uri.EscapeDataString(ApiKey!)}";
            using var json = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            if (json.RootElement.TryGetProperty("Global Quote", out var quote)
                && quote.TryGetProperty("05. price", out var price)
                && decimal.TryParse(price.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                && value > 0)
                return value;
            logger.LogWarning("No price returned for {Symbol} (unknown symbol or rate limit).", symbol);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            // The exception message can contain the request URL, so it is not logged.
            logger.LogWarning("Price request for {Symbol} failed: {Error}", symbol, ex.GetType().Name);
        }
        return null;
    }
}

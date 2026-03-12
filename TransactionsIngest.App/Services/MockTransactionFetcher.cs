// Stands in for the real API during local development and testing.
// If a JSON file path is provided, it reads from there. If not (or if the file doesn't exist),
// it falls back to a small hardcoded dataset so the app always has something to work with.

using System.Text.Json;
using TransactionsIngest.App.Models;

namespace TransactionsIngest.App.Services;

public class MockTransactionFetcher : ITransactionFetcher
{
    private readonly string? _feedPath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public MockTransactionFetcher(string? feedPath = null)
    {
        _feedPath = feedPath;
    }

    public async Task<IReadOnlyList<TransactionDto>> FetchAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(_feedPath) && File.Exists(_feedPath))
        {
            var json = await File.ReadAllTextAsync(_feedPath, ct);
            return JsonSerializer.Deserialize<List<TransactionDto>>(json, JsonOptions)
                   ?? new List<TransactionDto>();
        }

        // Nothing configured or file not found — use built-in samples so the app still runs
        var now = DateTime.UtcNow;
        return new List<TransactionDto>
        {
            new() { TransactionId = "T-1001", CardNumber = "4111111111111111", LocationCode = "STO-01", ProductName = "Wireless Mouse",  Amount = 19.99m, Timestamp = now.AddHours(-2) },
            new() { TransactionId = "T-1002", CardNumber = "4000000000000002", LocationCode = "STO-02", ProductName = "USB-C Cable",    Amount = 25.00m, Timestamp = now.AddHours(-5) },
            new() { TransactionId = "T-1003", CardNumber = "5500000000000004", LocationCode = "STO-01", ProductName = "HDMI Adapter",   Amount = 14.99m, Timestamp = now.AddHours(-10) },
            new() { TransactionId = "T-1004", CardNumber = "378282246310005",  LocationCode = "STO-03", ProductName = "Laptop Stand",   Amount = 45.00m, Timestamp = now.AddHours(-20) },
            new() { TransactionId = "T-1005", CardNumber = "6011111111111117", LocationCode = "STO-02", ProductName = "Keyboard Cover", Amount = 12.50m, Timestamp = now.AddHours(-23) },
        };
    }
}

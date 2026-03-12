// This is the shape we expect from the API response.
// It's a record (not a class) so tests can use "with" expressions to tweak individual fields
// without building a whole new object from scratch.

using System.Text.Json.Serialization;

namespace TransactionsIngest.App.Models;

public record TransactionDto
{
    [JsonPropertyName("transactionId")]
    public string TransactionId { get; set; } = string.Empty;

    [JsonPropertyName("cardNumber")]
    public string CardNumber { get; set; } = string.Empty;

    [JsonPropertyName("locationCode")]
    public string LocationCode { get; set; } = string.Empty;

    [JsonPropertyName("productName")]
    public string ProductName { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }
}

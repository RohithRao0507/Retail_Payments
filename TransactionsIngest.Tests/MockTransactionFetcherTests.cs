using System.Text.Json;
using TransactionsIngest.App.Models;
using TransactionsIngest.App.Services;

namespace TransactionsIngest.Tests;

public class MockTransactionFetcherTests : IDisposable
{
    private readonly string _tempFile = Path.GetTempFileName();

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }

    [Fact]
    public async Task FetchAsync_WithNullPath_ReturnsBuiltInSampleData()
    {
        var fetcher = new MockTransactionFetcher(null);
        var result = await fetcher.FetchAsync();

        Assert.NotEmpty(result);
    }

    [Fact]
    public async Task FetchAsync_WithValidJsonFile_ReturnsExpectedRecords()
    {
        var dtos = new[]
        {
            new TransactionDto { TransactionId = "T-999", CardNumber = "0000", LocationCode = "X", ProductName = "Y", Amount = 1m, Timestamp = DateTime.UtcNow }
        };
        await File.WriteAllTextAsync(_tempFile, JsonSerializer.Serialize(dtos));

        var fetcher = new MockTransactionFetcher(_tempFile);
        var result = await fetcher.FetchAsync();

        Assert.Single(result);
        Assert.Equal("T-999", result[0].TransactionId);
    }

    [Fact]
    public async Task FetchAsync_WithNonExistentPath_ReturnsBuiltInSampleData()
    {
        var fetcher = new MockTransactionFetcher("/this/does/not/exist.json");
        var result = await fetcher.FetchAsync();

        Assert.NotEmpty(result);
    }
}

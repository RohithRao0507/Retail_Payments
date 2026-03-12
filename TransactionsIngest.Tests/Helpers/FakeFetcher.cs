using TransactionsIngest.App.Models;
using TransactionsIngest.App.Services;

namespace TransactionsIngest.Tests.Helpers;


// In-test stub that returns a caller-supplied list of DTOs.
// Allows each test to control the snapshot without touching the filesystem.

public class FakeFetcher : ITransactionFetcher
{
    private readonly IReadOnlyList<TransactionDto> _data;

    public FakeFetcher(params TransactionDto[] data)
    {
        _data = data;
    }

    public FakeFetcher(IEnumerable<TransactionDto> data)
    {
        _data = data.ToList();
    }

    public Task<IReadOnlyList<TransactionDto>> FetchAsync(CancellationToken ct = default)
        => Task.FromResult(_data);
}

// Defines the contract for anything that can supply a list of transactions.
// Having this interface means the ingestion logic doesn't care whether the data
// comes from a real HTTP call or a local JSON file — both look identical to IngestService.

using TransactionsIngest.App.Models;

namespace TransactionsIngest.App.Services;

public interface ITransactionFetcher
{
    Task<IReadOnlyList<TransactionDto>> FetchAsync(CancellationToken ct = default);
}

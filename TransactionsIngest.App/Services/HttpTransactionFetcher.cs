// The production fetcher — calls the real payments gateway over HTTP and deserializes the response.
// Swapping this in is just a matter of setting ApiBaseUrl in appsettings.json and
// leaving MockFeedPath empty.

using System.Text.Json;
using TransactionsIngest.App.Configuration;
using TransactionsIngest.App.Models;

namespace TransactionsIngest.App.Services;

public class HttpTransactionFetcher : ITransactionFetcher
{
    private readonly HttpClient _http;
    private readonly IngestSettings _settings;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public HttpTransactionFetcher(HttpClient http, IngestSettings settings)
    {
        _http = http;
        _settings = settings;
    }

    public async Task<IReadOnlyList<TransactionDto>> FetchAsync(CancellationToken ct = default)
    {
        var url = _settings.ApiBaseUrl.TrimEnd('/') + "/" + _settings.ApiPath.TrimStart('/');
        var response = await _http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();

        var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<List<TransactionDto>>(stream, JsonOptions, ct)
               ?? new List<TransactionDto>();
    }
}

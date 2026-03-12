// Strongly-typed binding for the "Ingest" section of appsettings.json.
// All settings can also be overridden via environment variables using the Ingest__ prefix,
// which makes it easy to configure the app in Docker or CI without touching the file.

namespace TransactionsIngest.App.Configuration;

public class IngestSettings
{
    // The root URL of the real payments gateway — leave empty to use the mock feed instead
    public string ApiBaseUrl { get; set; } = string.Empty;

    // Path appended to ApiBaseUrl when making the live API call
    public string ApiPath { get; set; } = "/api/transactions/last24h";

    public string ConnectionString { get; set; } = "Data Source=transactions.db";

    // Point this to a local JSON file to skip the real HTTP call entirely
    public string? MockFeedPath { get; set; }

    // How far back we look when deciding what's "recent" — defaults to 24 hours
    public int IngestWindowHours { get; set; } = 24;
}

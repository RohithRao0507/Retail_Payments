// Entry point for the ingestion job. This file wires everything together:
// reads config, sets up the database, picks the right fetcher (mock or real HTTP),
// then hands off to IngestService to do the actual work.
// Exit code 0 means success, 1 means something went wrong.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TransactionsIngest.App.Configuration;
using TransactionsIngest.App.Data;
using TransactionsIngest.App.Services;

// ── Configuration ─────────────────────────────────────────────────────────────
var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddEnvironmentVariables()
    .Build();

var settings = config.GetSection("Ingest").Get<IngestSettings>()
               ?? new IngestSettings();

// ── Database ──────────────────────────────────────────────────────────────────
var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite(settings.ConnectionString)
    .Options;

await using var db = new AppDbContext(dbOptions);
await db.Database.EnsureCreatedAsync(); // creates the schema on first run, safe to call on an existing DB

// ── Transaction Fetcher ───────────────────────────────────────────────────────
ITransactionFetcher fetcher;

if (!string.IsNullOrWhiteSpace(settings.MockFeedPath) || string.IsNullOrWhiteSpace(settings.ApiBaseUrl))
{
    // No real API URL provided, or a mock feed is explicitly configured — go with the mock
    fetcher = new MockTransactionFetcher(settings.MockFeedPath);
    Console.WriteLine(string.IsNullOrWhiteSpace(settings.MockFeedPath)
        ? "[INFO] No API URL configured — using built-in sample data."
        : $"[INFO] Using mock feed: {settings.MockFeedPath}");
}
else
{
    var http = new HttpClient();
    fetcher = new HttpTransactionFetcher(http, settings);
    Console.WriteLine($"[INFO] Fetching from API: {settings.ApiBaseUrl}{settings.ApiPath}");
}

// ── Ingest Run ────────────────────────────────────────────────────────────────
var service = new IngestService(db, fetcher, settings);

Console.WriteLine($"[INFO] Starting ingestion run at {DateTime.UtcNow:O} (window: last {settings.IngestWindowHours}h)");

try
{
    var summary = await service.RunAsync();

    Console.WriteLine("[INFO] Run complete.");
    Console.WriteLine($"       Inserted : {summary.Inserted}");
    Console.WriteLine($"       Updated  : {summary.Updated}");
    Console.WriteLine($"       Revoked  : {summary.Revoked}");
    Console.WriteLine($"       Finalized: {summary.Finalized}");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[ERROR] Ingestion failed: {ex.Message}");
    Console.Error.WriteLine(ex.StackTrace);
    return 1;
}

return 0;

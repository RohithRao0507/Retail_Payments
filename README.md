# TransactionsIngest

A .NET 10 Console application that reliably ingests the last-24-hour card-transaction snapshot from a retail payments gateway, reconciles late arrivals, marks revoked transactions, and finalizes records that have aged out of the window inside a single database transaction per run.

---

## Quick Start

### Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | **10.0** or later |
| SQLite | bundled via `Microsoft.Data.Sqlite` — no separate install needed |

### Build

```bash
git clone <your-repo-url>
cd Retail_Payments
dotnet build --configuration Release
```

### Run (with mock data)

The app ships with a `mock_feed.json` file and defaults to reading from it. No external API is needed.

```bash
cd TransactionsIngest.App
dotnet run --configuration Release
```

Expected output on first run:

```
[INFO] Using mock feed: mock_feed.json
[INFO] Starting ingestion run at 2026-03-12T... (window: last 24h)
[INFO] Run complete.
       Inserted : 5
       Updated  : 0
       Revoked  : 0
       Finalized: 0
```

Running again with the same feed is idempotent:

```
[INFO] Run complete.
       Inserted : 0
       Updated  : 0
       Revoked  : 0
       Finalized: 0
```

### Run (with a real API)

Edit `TransactionsIngest.App/appsettings.json`:

```json
{
  "Ingest": {
    "ApiBaseUrl": "https://your-gateway.example.com",
    "ApiPath": "/api/transactions/last24h",
    "ConnectionString": "Data Source=transactions.db",
    "MockFeedPath": "",
    "IngestWindowHours": 24
  }
}
```

Setting `MockFeedPath` to an empty string and providing `ApiBaseUrl` switches the app to the real HTTP fetcher.

### Run Tests

```bash
cd Retail_Payments
dotnet test --configuration Release
```

All 26 tests should pass:

```
Total tests: 26
     Passed: 26
```

---

## Project Structure

```
Retail_Payments/
├── TransactionsIngest.App/          # Console application
│   ├── Configuration/
│   │   └── IngestSettings.cs        # Strongly-typed appsettings binding
│   ├── Data/
│   │   └── AppDbContext.cs          # EF Core DbContext (code-first, SQLite)
│   ├── Models/
│   │   ├── AuditLog.cs              # Immutable change record
│   │   ├── Transaction.cs           # Main entity with Status enum
│   │   └── TransactionDto.cs        # JSON deserialization shape
│   ├── Services/
│   │   ├── CardHasher.cs            # SHA-256 card masking utility
│   │   ├── HttpTransactionFetcher.cs # Real HTTP implementation
│   │   ├── ITransactionFetcher.cs   # Fetcher abstraction
│   │   ├── IngestService.cs         # Core orchestration logic
│   │   └── MockTransactionFetcher.cs # File/in-memory mock
│   ├── appsettings.json             # Configuration
│   ├── mock_feed.json               # Sample transactions for local testing
│   └── Program.cs                  # Entry point / wiring
│
└── TransactionsIngest.Tests/        # xUnit test project
    ├── Helpers/
    │   ├── DbFactory.cs             # Isolated per-test SQLite DB
    │   └── FakeFetcher.cs           # In-memory ITransactionFetcher stub
    ├── CardHasherTests.cs
    ├── IngestServiceTests.cs        # Core logic tests (insert, update, revoke, finalize, idempotency)
    └── MockTransactionFetcherTests.cs
```

---

## Architecture & Approach

### Single-Run Design

The app is designed to be invoked once per hour by an external scheduler (cron, Task Scheduler, Kubernetes CronJob). It performs all work in one pass and exits with code `0` on success or `1` on failure.

### Ingestion Pipeline (one DB transaction)

```
Fetch snapshot (HTTP or mock)
        │
        ▼
Open DB transaction
        │
        ├── For each DTO in snapshot:
        │       ├── Not in DB → INSERT + audit "Insert"
        │       └── In DB:
        │               ├── Finalized → skip (immutable)
        │               ├── Field(s) changed → UPDATE + audit per field
        │               └── Was Revoked → reinstate to Active
        │
        ├── For each Active row within window not in snapshot:
        │       └── Mark Revoked + audit "Revoked"
        │
        └── For each Active row with TransactionTime < windowStart:
                └── Mark Finalized + audit "Finalized"
        │
Commit (or Rollback on error)
```

### Idempotency

The entire pipeline runs inside a single `IDbContextTransaction`. If anything fails, the transaction rolls back and the database is left unchanged. Re-running with identical input produces no new rows and no new audit logs.

### Card Privacy

`CardNumber` is never stored in plaintext. The `CardHasher` utility:
- Stores a **SHA-256 hex digest** (64-char string) for comparison
- Stores the **last 4 digits** for display / reconciliation

### Audit Trail

Every change is recorded in the `AuditLogs` table:

| ChangeType | When written |
|---|---|
| `Insert` | New transaction created |
| `FieldUpdate` | One row per changed field (Amount, Location, etc.) |
| `Revoked` | Transaction disappeared from the 24h window snapshot |
| `StatusChange` | Revoked transaction reappeared and was reinstated |
| `Finalized` | Transaction aged out of the 24h window |

### Finalization (optional feature, implemented)

Any `Active` record whose `TransactionTime` falls before `windowStart` is atomically marked `Finalized`. Finalized records are loaded during upsert solely to detect and skip them — they are never modified again.

---

## Configuration Reference

All settings live under the `"Ingest"` key in `appsettings.json` and can be overridden via environment variables (prefix: `Ingest__`).

| Key | Default | Description |
|---|---|---|
| `ApiBaseUrl` | `""` | Base URL of the real transactions API |
| `ApiPath` | `/api/transactions/last24h` | Path appended to `ApiBaseUrl` |
| `ConnectionString` | `Data Source=transactions.db` | SQLite connection string |
| `MockFeedPath` | `mock_feed.json` | Path to a local JSON file used as mock feed; leave empty to use the real API |
| `IngestWindowHours` | `24` | Look-back window in hours |

---

## Assumptions

1. **`TransactionId` is a stable string** — the spec shows string values like `"T-1001"`. The model stores it as `string` with a unique index.
2. **All timestamps from the API are UTC** — `DateTime.SpecifyKind(..., DateTimeKind.Utc)` is applied on every inbound value.
3. **Revocation only applies within the window** — a record whose `TransactionTime` is older than 24 hours is finalized, not revoked.
4. **Schema is managed by `EnsureCreated`** — sufficient for a coding exercise. A production system would use EF Core Migrations.
5. **The app is single-instance** — no distributed locking is needed; the DB transaction provides sufficient isolation.
6. **Card number format** — the API may send any string; we hash whatever we receive and take the last 4 characters.

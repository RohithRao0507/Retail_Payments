# Challenges, Solutions & Code Highlights

This document covers the technical challenges encountered during the implementation of **TransactionsIngest**, how each was solved, and the specific parts of the code worth highlighting during review.

---

## Challenges & How They Were Solved

### 1. Guaranteed Idempotency Without an Explicit "Run ID"

**Problem:** Our requirement is that running the job multiple times with the same input produces no duplicates and no spurious audit log entries. The naive approach — just checking whether a record exists before inserting — is not atomic and can fail under a retry scenario.

**Solution:** The entire pipeline (upsert, revocation, finalization) is wrapped in a single `IDbContextTransaction`. If any step fails, the database rolls back to exactly the state before the run. Because EF Core's change tracker detects whether an entity is actually dirty before issuing SQL, a second run with the same snapshot produces zero `UPDATE` statements, which means zero new audit logs.

> See: `IngestService.RunAsync()` — the `await using var dbTx = await _db.Database.BeginTransactionAsync(ct);` block.

---

### 2. Field-Level Change Detection Without a History Framework

**Problem:** We have to record *what changed* for every update. Using a full audit framework (like `Audit.NET`) would have been overkill; rolling a custom solution risks being verbose and error-prone.

**Solution:** A compact generic local function `Check<T>` inside `DetectAndApplyChanges` handles every field in 2 lines. It compares the stored value against the incoming value, writes one `AuditLog` row per differing field, and applies the new value to the entity — all without repeating the compare/write/apply pattern.

```csharp
void Check<T>(string fieldName, T stored, T incoming, Action<T> apply)
    where T : notnull, IEquatable<T>
{
    if (!stored.Equals(incoming))
    {
        AppendAudit(row, "FieldUpdate", fieldName, stored.ToString(), incoming.ToString(), now);
        apply(incoming);
        anyChange = true;
    }
}
```

This means adding a new tracked field is a single additional `Check(...)` call — no scattered if-statements.

---

### 3. Finalized Records Re-Appearing in the Snapshot

**Problem:** A finalized record (one whose `TransactionTime` has aged past the window) might still appear in a subsequent API snapshot if the upstream system re-sends it. Naively loading only non-finalized rows into the dictionary and then letting the "new record" branch execute would trigger a `UNIQUE constraint failed` SQL error.

**Solution:** All rows (including `Finalized`) are loaded into the `existingRows` dictionary. The upsert loop checks `if (existing.Status == TransactionStatus.Finalized) continue;` as the very first guard. Finalized rows are therefore visible to the lookup but protected from modification.

> See: `IngestService.RunAsync()`, the `existingRows` dictionary load and the `Finalized` guard at the top of the upsert loop.

---

### 4. Card Number Privacy

**Problem:** document says *"You may store only hashed and/or last 4 for privacy."* Storing raw PANs (Primary Account Numbers) is a **PCI-DSS violation.**

**Solution:** The `CardHasher` utility applies SHA-256 over the raw card number before any persistence. The hash is used for comparison (detecting card changes between runs) while the last 4 digits are stored separately for display and reconciliation purposes. The raw number is never written to any column, log, or file.

```csharp
public static string Hash(string cardNumber) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cardNumber)))
           .ToLowerInvariant();
```

---

### 5. Timestamp Drift in Tests

**Problem:** Using `DateTime.UtcNow` directly inside test helper methods caused the same logical "same transaction" to have a different `TransactionTime` on each `RunAsync()` call, spuriously triggering a `FieldUpdate` audit log on `TransactionTime`.

**Solution:** Tests that span multiple runs now compute their timestamps once before any run and reuse the same variable. The design insight this surfaced is that `DateTime.UtcNow` in DTO helpers must be captured before the test begins, not at the moment each DTO is constructed.

> See: `IngestServiceTests.MultipleFieldsChanged_EachGetSeparateAuditLog` and `FinalizedTransaction_AmountNotUpdated`.

---

### 6. Revocation vs. Finalization Boundary

**Problem:** A transaction that is both missing from the snapshot *and* older than 24 hours must not be double-processed (revoked then finalized).

**Solution:** The revocation loop only targets `Active` records within the window (`TransactionTime >= windowStart`). The finalization step only targets `Active` records outside the window (`TransactionTime < windowStart`). The two sets are mutually exclusive by definition of `windowStart`.

---

### 7. Reinstatement of Revoked Transactions

**Problem:** The spec mentions late arrivals. A transaction could be revoked in one run (because it was missing) and then reappear in the next snapshot (late arrival from the POS). Simply applying updates without reinstating the status would leave the record in `Revoked` with changed fields but no active status.

**Solution:** After applying field-level changes, if the existing record's status is `Revoked`, the service reinstates it to `Active` and writes a `StatusChange` audit log entry.

---

## Code Highlights

### `IngestService.cs` — Core Orchestration

The single most important file. Points to note:

- **Three-phase structure** (Upsert → Revoke → Finalize) is clearly commented and sequenced inside one transaction.
- Network I/O (`FetchAsync`) happens *before* the transaction opens, so the DB write lock is held for the shortest possible time.
- `SaveChangesAsync` is called between the upsert and the revocation phases so that newly-inserted rows get database-assigned IDs (required for their `AuditLog` foreign key).

### `CardHasher.cs` — Privacy by Design

Simple, static, testable, zero dependencies. Demonstrates security awareness without over-engineering.

### `ITransactionFetcher` + `MockTransactionFetcher` + `HttpTransactionFetcher`

A clean interface with two implementations allows:
- Local development and CI to run without any external dependency.
- Tests to inject a `FakeFetcher` with exactly the data each test case needs.
- Production to swap in `HttpTransactionFetcher` via `appsettings.json` with zero code changes.

### `DbFactory` + `FakeFetcher` in Tests

Each test gets its own isolated SQLite file (created with `Guid.NewGuid()`), deleted in `Dispose()`. This eliminates test-to-test interference completely without needing an in-memory provider, which can behave differently from a real SQLite file (particularly around transactions and constraints).



## What I Would Do Differently in Production

1. **EF Core Migrations** instead of `EnsureCreated` — for safe schema evolution across deployments.
2. **`ILogger<T>`** wired via `Microsoft.Extensions.Logging` — structured logs instead of `Console.WriteLine`.
3. **Retry policy** on the HTTP fetcher via Polly — transient network failures should not abort the entire run.
4. **Metrics / health check** — emit a gauge for `inserted`, `updated`, `revoked` to a monitoring system (Prometheus, CloudWatch, etc.).
5. **Distributed lock** (e.g., SQLite advisory lock or Redis) if the app ever runs on multiple instances to prevent race conditions.
6. **Connection resiliency** — EF Core SQLite retry-on-busy for concurrent read-heavy workloads.


### Test Coverage

| Scenario | Test |
|---|---|
| New transactions inserted | `NewTransactions_AreInserted` |
| Insert produces audit log | `NewTransaction_ProducesInsertAuditLog` |
| Amount change detected | `ChangedAmount_ProducesFieldUpdateAuditLog` |
| Location change detected | `ChangedLocation_ProducesFieldUpdateAuditLog` |
| Product change detected | `ChangedProduct_ProducesFieldUpdateAuditLog` |
| Idempotency — no duplicates | `RepeatedRunWithSameInput_ProducesNoDuplicates` |
| Idempotency — no spurious logs | `RepeatedRunWithSameInput_DoesNotAddSpuriousAuditLogs` |
| Missing transaction revoked | `TransactionMissingFromSnapshot_IsRevoked` |
| Revoked → audit log written | `RevokedTransaction_HasRevokedAuditLog` |
| Revoked transaction reinstated | `RevokedTransaction_ThatReappears_IsReinstated` |
| Old transaction finalized | `TransactionOlderThan24h_IsFinalized` |
| Finalized record not re-affected | `FinalizedTransaction_IsNotAffectedByLaterRuns` |
| Finalized record not updated | `FinalizedTransaction_AmountNotUpdated` |
| Card stored as hash + last4 | `CardNumber_IsStoredAsHashAndLast4` |
| Multiple fields → separate logs | `MultipleFieldsChanged_EachGetSeparateAuditLog` |
| SHA-256 hash correctness | `CardHasherTests` (5 cases) |
| Mock fetcher file/fallback | `MockTransactionFetcherTests` (3 cases) |

**Total: 26 tests, all green.**
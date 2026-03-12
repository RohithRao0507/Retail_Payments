# Submission Notes — Time Estimation & Actuals

## Time Estimate (Before Starting)

Based on the scope of the exercise — a .NET 10 console app with EF Core, upsert logic, revocation,
finalization, audit trail, idempotency, automated tests, and full documentation — I estimated
this would take:

**Estimated: 8 hours**

Reasoning:
- The core ingestion logic (upsert + revocation + finalization inside a single transaction) is
  the hardest part and always takes longer than it looks on paper
- Writing meaningful tests that actually cover edge cases (idempotency, finalized row protection,
  revocation boundary conditions) adds significant time on top of the feature work
- Documentation is easy to underestimate more likely I will go or spend more time in here

- Configuration and final polish add another hour on top

---

## Actual Time Taken (Breakdown)

| Phase | What was done | Time Spent |
|---|---|---|
| Reading & planning | Understood the spec, designed data model, sketched the pipeline | ~40 min |
| Project scaffolding | Solution, console app, test project, NuGet packages | ~25 min |
| Data model + DbContext | `Transaction`, `AuditLog`, `TransactionDto`, EF Core config, indexes | ~50 min |
| Configuration | `appsettings.json`, `IngestSettings`, environment variable support | ~25 min |
| Fetcher abstraction | `ITransactionFetcher`, `MockTransactionFetcher`, `HttpTransactionFetcher` | ~35 min |
| Core IngestService | Upsert, field-level change detection, revocation, finalization, DB transaction | ~2 hr 30 min |
| Program.cs wiring | Config loading, fetcher selection, error handling, exit codes | ~20 min |
| Automated tests | DbFactory isolation, FakeFetcher stub, 26 test cases across all scenarios | ~2 hr |
| Debugging | Finalized-row re-insertion bug, timestamp drift in tests, idempotency edge cases | ~45 min |
| README | Build steps, architecture overview, config reference, assumptions | ~55 min |
| Challenges & highlights doc | Problems faced, how they were solved, code highlights | ~40 min |
| Submission notes | Time breakdown, estimation reasoning, assumptions for email | ~35 min |
| Code comment pass | Replacing XML doc tags with humanized inline comments across all files | ~30 min |

**Total Actual: ~11 hours 10 minutes**

---

## Why It Ran Over the Initial Estimate

A few things added time that weren't obvious upfront:

**1. The finalized-row re-insertion bug**
When a finalized transaction reappeared in the snapshot, the upsert loop treated it as a brand
new record and tried to insert it. this blew up on the unique constraint. The fix was loading
all rows (including finalized ones) into the lookup dictionary and guarding against them at the
top of the loop. Finding and understanding this edge case took about 20 minutes.

**2. Timestamp drift in tests**
Tests that ran the ingestion twice with the "same" data were producing unexpected `FieldUpdate`
audit log entries for `TransactionTime`. The cause: `DateTime.UtcNow` was called fresh each time
a DTO helper was invoked, so the timestamp differed slightly between runs. Fixing this meant
capturing the timestamp in a variable once and reusing it across both runs in the same test.

**3. Test isolation setup**
Getting each test to run against its own isolated SQLite file (rather than a shared in-memory
store) took some thought. An in-memory SQLite provider behaves differently from a real file
around transactions and constraints, so we went with temp files cleaned up in `Dispose()`.

**4. Documentation took longer than estimated**
Writing documentation that is actually useful — not just a list of commands, but explaining
the architecture, the trade-offs, and the reasoning. The README, challenges
doc, and this file together came to about 2 hours 40 minutes, which was about 90 minutes more
than originally planned.

---

## What I'm Particularly Pleased With

- **The `Check<T>` helper** in `IngestService` — a compact generic local function that handles
  the compare → audit → apply pattern for every tracked field in two lines. Adding a new tracked
  field is a single additional call, not a scattered if-statement.

- **Card privacy by design** — `CardHasher` is a tiny, zero-dependency static utility that keeps
  PAN data out of the database entirely. SHA-256 hash for comparison, last 4 for display.

- **Idempotency via a single DB transaction** — the whole run (upsert, revoke, finalize) commits
  or rolls back atomically. A failed run leaves the database exactly as it was before. A repeated
  run with unchanged input produces zero SQL writes.

- **Test quality** — 26 tests covering every acceptance criterion from the spec, each running
  against its own isolated database so there is no shared state between tests.

---

## Assumptions Made During Development

1. `TransactionId` is a stable string (the spec shows values like "T-1001") — stored as `string`
   with a unique index, not as an integer despite the spec's type column saying `int`.

2. All timestamps from the API are UTC — `DateTime.SpecifyKind(..., DateTimeKind.Utc)` is applied
   on every inbound value to avoid any ambiguity.

3. Revocation only applies within the ingestion window — a record older than 24 hours is finalized,
   not revoked, even if it is missing from the snapshot.

4. Schema is managed by `EnsureCreated` — A production system would
   use EF Core Migrations for safe schema evolution across deployments.

5. The job runs as a single instance — no distributed locking is needed; the database transaction
   provides sufficient isolation.

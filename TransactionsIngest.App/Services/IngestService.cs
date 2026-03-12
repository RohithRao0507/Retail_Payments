// The heart of the application — orchestrates everything that happens during one ingestion run.
// It fetches the latest snapshot, upserts each transaction, revokes anything that went missing,
// and finalizes records that have aged past the 24-hour window.
// The whole thing runs inside a single database transaction so a failed run leaves no partial state.

using Microsoft.EntityFrameworkCore;
using TransactionsIngest.App.Configuration;
using TransactionsIngest.App.Data;
using TransactionsIngest.App.Models;

namespace TransactionsIngest.App.Services;

public class IngestService
{
    private readonly AppDbContext _db;
    private readonly ITransactionFetcher _fetcher;
    private readonly IngestSettings _settings;

    public IngestService(AppDbContext db, ITransactionFetcher fetcher, IngestSettings settings)
    {
        _db = db;
        _fetcher = fetcher;
        _settings = settings;
    }

    public async Task<IngestSummary> RunAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var windowStart = now.AddHours(-_settings.IngestWindowHours);
        var summary = new IngestSummary();

        // Fetch the snapshot before opening the DB transaction — no reason to hold a write lock
        // while we're waiting on a network call
        var snapshot = await _fetcher.FetchAsync(ct);
        var snapshotIds = snapshot.Select(t => t.TransactionId).ToHashSet(StringComparer.Ordinal);

        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);

        try
        {
            // Pull everything into memory so we can do lookups without extra round-trips.
            // We load finalized rows too — otherwise a finalized transaction appearing in the
            // snapshot again would look "new" and blow up on the unique constraint.
            var existingRows = await _db.Transactions
                .ToDictionaryAsync(t => t.TransactionId, ct);

            // ── Step 1: Upsert ──────────────────────────────────────────────────
            foreach (var dto in snapshot)
            {
                if (existingRows.TryGetValue(dto.TransactionId, out var existing))
                {
                    // Finalized rows are locked — we never touch them again
                    if (existing.Status == TransactionStatus.Finalized)
                        continue;

                    var changed = DetectAndApplyChanges(existing, dto, now);
                    if (changed)
                    {
                        existing.UpdatedAt = now;
                        summary.Updated++;
                    }

                    // If this transaction was revoked but just showed up in the snapshot again,
                    // that's a late arrival — reinstate it and note the status flip
                    if (existing.Status == TransactionStatus.Revoked)
                    {
                        AppendAudit(existing, "StatusChange", nameof(existing.Status),
                                    TransactionStatus.Revoked.ToString(),
                                    TransactionStatus.Active.ToString(), now);
                        existing.Status = TransactionStatus.Active;
                        existing.UpdatedAt = now;
                    }
                }
                else
                {
                    var row = MapToEntity(dto, now);
                    _db.Transactions.Add(row);
                    AppendAudit(row, "Insert", null, null, dto.TransactionId, now);
                    summary.Inserted++;
                }
            }

            // Save inserts first so new rows get their database IDs before we try to attach audit logs
            await _db.SaveChangesAsync(ct);

            // ── Step 2: Revocation ───────────────────────────────────────────────
            // Any active transaction that was in the DB, is still within the 24h window,
            // but didn't show up in today's snapshot — that one gets revoked
            foreach (var row in existingRows.Values)
            {
                if (row.Status == TransactionStatus.Active
                    && row.TransactionTime >= windowStart
                    && !snapshotIds.Contains(row.TransactionId))
                {
                    row.Status = TransactionStatus.Revoked;
                    row.UpdatedAt = now;
                    AppendAudit(row, "Revoked", nameof(row.Status),
                                TransactionStatus.Active.ToString(),
                                TransactionStatus.Revoked.ToString(), now);
                    summary.Revoked++;
                }
            }

            // ── Step 3: Finalization ─────────────────────────────────────────────
            // Transactions whose timestamp has passed the window boundary get locked.
            // Once finalized, a record will never be updated or revoked in future runs.
            var toFinalize = await _db.Transactions
                .Where(t => t.Status == TransactionStatus.Active
                         && t.TransactionTime < windowStart)
                .ToListAsync(ct);

            foreach (var row in toFinalize)
            {
                row.Status = TransactionStatus.Finalized;
                row.UpdatedAt = now;
                AppendAudit(row, "Finalized", nameof(row.Status),
                            TransactionStatus.Active.ToString(),
                            TransactionStatus.Finalized.ToString(), now);
                summary.Finalized++;
            }

            await _db.SaveChangesAsync(ct);
            await dbTx.CommitAsync(ct);
        }
        catch
        {
            await dbTx.RollbackAsync(ct);
            throw;
        }

        return summary;
    }

    // Walks through every tracked field and compares the stored value against what the API just sent.
    // For each field that differs, it writes one audit log entry and updates the entity in place.
    // Returns true if anything actually changed.
    private bool DetectAndApplyChanges(Transaction row, TransactionDto dto, DateTime now)
    {
        var anyChange = false;

        // A small local helper so we don't repeat the compare → audit → apply pattern for every field
        void Check<T>(string fieldName, T stored, T incoming, Action<T> apply)
            where T : notnull, IEquatable<T>
        {
            if (!stored.Equals(incoming))
            {
                AppendAudit(row, "FieldUpdate", fieldName,
                            stored.ToString(), incoming.ToString(), now);
                apply(incoming);
                anyChange = true;
            }
        }

        var newHash = CardHasher.Hash(dto.CardNumber);
        var newLast4 = CardHasher.Last4(dto.CardNumber);

        Check(nameof(Transaction.CardNumberHash), row.CardNumberHash, newHash,
              v => row.CardNumberHash = v);
        Check(nameof(Transaction.CardLast4), row.CardLast4, newLast4,
              v => row.CardLast4 = v);
        Check(nameof(Transaction.LocationCode), row.LocationCode, dto.LocationCode,
              v => row.LocationCode = v);
        Check(nameof(Transaction.ProductName), row.ProductName, dto.ProductName,
              v => row.ProductName = v);
        Check(nameof(Transaction.Amount), row.Amount, dto.Amount,
              v => row.Amount = v);
        Check(nameof(Transaction.TransactionTime), row.TransactionTime,
              DateTime.SpecifyKind(dto.Timestamp, DateTimeKind.Utc),
              v => row.TransactionTime = v);

        return anyChange;
    }

    private static Transaction MapToEntity(TransactionDto dto, DateTime now) => new()
    {
        TransactionId   = dto.TransactionId,
        CardNumberHash  = CardHasher.Hash(dto.CardNumber),
        CardLast4       = CardHasher.Last4(dto.CardNumber),
        LocationCode    = dto.LocationCode,
        ProductName     = dto.ProductName,
        Amount          = dto.Amount,
        TransactionTime = DateTime.SpecifyKind(dto.Timestamp, DateTimeKind.Utc),
        Status          = TransactionStatus.Active,
        CreatedAt       = now,
        UpdatedAt       = now
    };

    private static void AppendAudit(Transaction row, string changeType,
                                    string? field, string? oldVal, string? newVal,
                                    DateTime now)
    {
        row.AuditLogs.Add(new AuditLog
        {
            ChangeType = changeType,
            FieldName  = field,
            OldValue   = oldVal,
            NewValue   = newVal,
            ChangedAt  = now
        });
    }
}

// Returned at the end of each run so the caller (Program.cs) can print a readable summary
public record IngestSummary
{
    public int Inserted  { get; set; }
    public int Updated   { get; set; }
    public int Revoked   { get; set; }
    public int Finalized { get; set; }
}

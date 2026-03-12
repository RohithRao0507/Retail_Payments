using Microsoft.EntityFrameworkCore;
using TransactionsIngest.App.Configuration;
using TransactionsIngest.App.Models;
using TransactionsIngest.App.Services;
using TransactionsIngest.Tests.Helpers;

namespace TransactionsIngest.Tests;

public class IngestServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly App.Data.AppDbContext _db;
    private readonly IngestSettings _settings = new() { IngestWindowHours = 24 };

    public IngestServiceTests()
    {
        _db = DbFactory.Create(out _dbPath);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    // ── Helper ────────────────────────────────────────────────────────────────

    private TransactionDto MakeDto(string id, decimal amount = 10m,
        string product = "Widget", string location = "STO-01",
        string card = "4111111111111111", DateTime? timestamp = null) => new()
    {
        TransactionId = id,
        CardNumber    = card,
        LocationCode  = location,
        ProductName   = product,
        Amount        = amount,
        Timestamp     = timestamp ?? DateTime.UtcNow.AddHours(-1)
    };

    private IngestService Build(params TransactionDto[] dtos)
        => new(_db, new FakeFetcher(dtos), _settings);

    // ── Insert ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task NewTransactions_AreInserted()
    {
        var svc = Build(MakeDto("T-001"), MakeDto("T-002"));

        var summary = await svc.RunAsync();

        Assert.Equal(2, summary.Inserted);
        Assert.Equal(0, summary.Updated);
        Assert.Equal(2, await _db.Transactions.CountAsync());
    }

    [Fact]
    public async Task NewTransaction_ProducesInsertAuditLog()
    {
        var svc = Build(MakeDto("T-001"));
        await svc.RunAsync();

        var log = await _db.AuditLogs.SingleAsync(a => a.ChangeType == "Insert");
        Assert.Equal("T-001", log.NewValue);
    }

    // ── Update ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ChangedAmount_ProducesFieldUpdateAuditLog()
    {
        // First run — insert
        await Build(MakeDto("T-001", amount: 10m)).RunAsync();

        // Second run — same ID, different amount
        var summary = await Build(MakeDto("T-001", amount: 99m)).RunAsync();

        Assert.Equal(0, summary.Inserted);
        Assert.Equal(1, summary.Updated);

        var log = await _db.AuditLogs
            .Where(a => a.ChangeType == "FieldUpdate" && a.FieldName == nameof(Transaction.Amount))
            .SingleAsync();

        Assert.Equal("10", log.OldValue);
        Assert.Equal("99", log.NewValue);
    }

    [Fact]
    public async Task ChangedLocation_ProducesFieldUpdateAuditLog()
    {
        await Build(MakeDto("T-001", location: "STO-01")).RunAsync();
        await Build(MakeDto("T-001", location: "STO-99")).RunAsync();

        var log = await _db.AuditLogs
            .Where(a => a.ChangeType == "FieldUpdate" && a.FieldName == nameof(Transaction.LocationCode))
            .SingleAsync();

        Assert.Equal("STO-01", log.OldValue);
        Assert.Equal("STO-99", log.NewValue);
    }

    [Fact]
    public async Task ChangedProduct_ProducesFieldUpdateAuditLog()
    {
        await Build(MakeDto("T-001", product: "Widget")).RunAsync();
        await Build(MakeDto("T-001", product: "Gadget")).RunAsync();

        var log = await _db.AuditLogs
            .Where(a => a.ChangeType == "FieldUpdate" && a.FieldName == nameof(Transaction.ProductName))
            .SingleAsync();

        Assert.Equal("Widget", log.OldValue);
        Assert.Equal("Gadget", log.NewValue);
    }

    // ── Idempotency ───────────────────────────────────────────────────────────

    [Fact]
    public async Task RepeatedRunWithSameInput_ProducesNoDuplicates()
    {
        var dto = MakeDto("T-001");

        await Build(dto).RunAsync();
        var summary2 = await Build(dto).RunAsync();

        Assert.Equal(0, summary2.Inserted);
        Assert.Equal(0, summary2.Updated);
        Assert.Equal(1, await _db.Transactions.CountAsync());
    }

    [Fact]
    public async Task RepeatedRunWithSameInput_DoesNotAddSpuriousAuditLogs()
    {
        var dto = MakeDto("T-001");

        await Build(dto).RunAsync();
        var logsAfterFirst = await _db.AuditLogs.CountAsync();

        await Build(dto).RunAsync();
        var logsAfterSecond = await _db.AuditLogs.CountAsync();

        Assert.Equal(logsAfterFirst, logsAfterSecond);
    }

    // ── Revocation ────────────────────────────────────────────────────────────

    [Fact]
    public async Task TransactionMissingFromSnapshot_IsRevoked()
    {
        // Run 1: T-001 and T-002 present
        await Build(MakeDto("T-001"), MakeDto("T-002")).RunAsync();

        // Run 2: only T-001 present — T-002 should be revoked
        var summary = await Build(MakeDto("T-001")).RunAsync();

        Assert.Equal(1, summary.Revoked);

        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-002");
        Assert.Equal(TransactionStatus.Revoked, row.Status);
    }

    [Fact]
    public async Task RevokedTransaction_HasRevokedAuditLog()
    {
        await Build(MakeDto("T-001"), MakeDto("T-002")).RunAsync();
        await Build(MakeDto("T-001")).RunAsync();

        var log = await _db.AuditLogs
            .Where(a => a.ChangeType == "Revoked")
            .SingleAsync();

        Assert.Equal(TransactionStatus.Active.ToString(), log.OldValue);
        Assert.Equal(TransactionStatus.Revoked.ToString(), log.NewValue);
    }

    [Fact]
    public async Task RevokedTransaction_ThatReappears_IsReinstated()
    {
        await Build(MakeDto("T-001"), MakeDto("T-002")).RunAsync();
        await Build(MakeDto("T-001")).RunAsync();                  // T-002 revoked

        // T-002 reappears
        await Build(MakeDto("T-001"), MakeDto("T-002")).RunAsync();

        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-002");
        Assert.Equal(TransactionStatus.Active, row.Status);
    }

    // ── Finalization ──────────────────────────────────────────────────────────

    [Fact]
    public async Task TransactionOlderThan24h_IsFinalized()
    {
        // Insert a row with a timestamp older than the window.
        var oldDto = MakeDto("T-OLD", timestamp: DateTime.UtcNow.AddHours(-25));
        var newDto = MakeDto("T-NEW");

        // Run 1: both inserted (T-OLD is out of window, T-NEW is inside)
        var summary1 = await Build(oldDto, newDto).RunAsync();

        Assert.Equal(1, summary1.Finalized);  // T-OLD finalized
        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-OLD");
        Assert.Equal(TransactionStatus.Finalized, row.Status);
    }

    [Fact]
    public async Task FinalizedTransaction_IsNotAffectedByLaterRuns()
    {
        var oldDto = MakeDto("T-OLD", amount: 10m, timestamp: DateTime.UtcNow.AddHours(-25));
        await Build(oldDto, MakeDto("T-NEW")).RunAsync();  // T-OLD finalized

        // Run 2: T-OLD still missing from snapshot — should NOT be revoked (already finalized)
        var summary2 = await Build(MakeDto("T-NEW")).RunAsync();

        Assert.Equal(0, summary2.Revoked);
        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-OLD");
        Assert.Equal(TransactionStatus.Finalized, row.Status);
    }

    [Fact]
    public async Task FinalizedTransaction_AmountNotUpdated()
    {
        var oldTs = DateTime.UtcNow.AddHours(-25);
        var newTs = DateTime.UtcNow.AddHours(-1);
        var oldDto = MakeDto("T-OLD", amount: 10m, timestamp: oldTs);
        var newDto = MakeDto("T-NEW", timestamp: newTs);
        await Build(oldDto, newDto).RunAsync();  // T-OLD finalized

        // Attempt to update finalized row via snapshot — should be silently ignored.
        var updatedDto = oldDto with { Amount = 999m };
        var summary2 = await Build(updatedDto, newDto).RunAsync();

        Assert.Equal(0, summary2.Inserted);   // not re-inserted
        Assert.Equal(0, summary2.Updated);    // not updated
        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-OLD");
        Assert.Equal(10m, row.Amount);
    }

    // ── Card Privacy ──────────────────────────────────────────────────────────

    [Fact]
    public async Task CardNumber_IsStoredAsHashAndLast4()
    {
        await Build(MakeDto("T-001", card: "4111111111111111")).RunAsync();

        var row = await _db.Transactions.SingleAsync(t => t.TransactionId == "T-001");

        Assert.Equal("1111", row.CardLast4);
        Assert.DoesNotContain("4111111111111111", row.CardNumberHash);
        Assert.Equal(64, row.CardNumberHash.Length); // SHA-256 hex is 64 chars
    }

    // ── Multiple Field Changes ────────────────────────────────────────────────

    [Fact]
    public async Task MultipleFieldsChanged_EachGetSeparateAuditLog()
    {
        // Pin the timestamp so TransactionTime does not vary between runs.
        // Must stay within the 24-hour window, so use "now minus 1 hour" captured once.
        var ts = DateTime.UtcNow.AddHours(-1);

        await Build(MakeDto("T-001", amount: 10m, product: "A", location: "STO-1", timestamp: ts)).RunAsync();
        await Build(MakeDto("T-001", amount: 20m, product: "B", location: "STO-2", timestamp: ts)).RunAsync();

        var fieldLogs = await _db.AuditLogs
            .Where(a => a.ChangeType == "FieldUpdate")
            .ToListAsync();

        Assert.Equal(3, fieldLogs.Count);
        Assert.Contains(fieldLogs, l => l.FieldName == nameof(Transaction.Amount));
        Assert.Contains(fieldLogs, l => l.FieldName == nameof(Transaction.ProductName));
        Assert.Contains(fieldLogs, l => l.FieldName == nameof(Transaction.LocationCode));
    }
}

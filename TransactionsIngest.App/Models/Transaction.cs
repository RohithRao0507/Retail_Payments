// This file defines the Transaction entity that gets persisted to the database.
// The card number is never stored raw — we keep a SHA-256 hash and the last 4 digits only.
// The Status field drives the whole lifecycle: Active → Revoked or Active → Finalized.

namespace TransactionsIngest.App.Models;

public enum TransactionStatus
{
    Active,
    Revoked,
    Finalized
}

public class Transaction
{
    public int Id { get; set; }

    // Comes from the upstream API — used as the stable key for upserts
    public string TransactionId { get; set; } = string.Empty;

    // SHA-256 hex of the full card number — lets us detect card changes without storing the PAN
    public string CardNumberHash { get; set; } = string.Empty;

    // Kept around so we can show something human-readable if needed
    public string CardLast4 { get; set; } = string.Empty;

    public string LocationCode { get; set; } = string.Empty;

    public string ProductName { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public DateTime TransactionTime { get; set; }

    public TransactionStatus Status { get; set; } = TransactionStatus.Active;

    // Set once when the row is first created, never touched again
    public DateTime CreatedAt { get; set; }

    // Updated any time the row changes — useful for debugging and auditing
    public DateTime UpdatedAt { get; set; }

    public ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
}

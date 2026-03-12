// Every time something meaningful changes on a Transaction, we write a row here.
// One row per changed field keeps the history granular — you can see exactly what
// flipped and when, without diffing entire snapshots.

namespace TransactionsIngest.App.Models;

public class AuditLog
{
    public int Id { get; set; }

    // Links back to the transaction this change belongs to
    public int TransactionDbId { get; set; }

    public Transaction Transaction { get; set; } = null!;

    // What kind of change this was: Insert, FieldUpdate, Revoked, StatusChange, or Finalized
    public string ChangeType { get; set; } = string.Empty;

    // Which field changed — only set for FieldUpdate entries, null for everything else
    public string? FieldName { get; set; }

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    // When this audit entry was written — always UTC
    public DateTime ChangedAt { get; set; }
}

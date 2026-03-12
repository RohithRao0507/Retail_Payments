// Sets up the SQLite database using EF Core code-first.
// Both tables (Transactions and AuditLogs) are configured here with their constraints,
// column types, and the foreign key that links audit entries back to their transaction.

using Microsoft.EntityFrameworkCore;
using TransactionsIngest.App.Models;

namespace TransactionsIngest.App.Data;

public class AppDbContext : DbContext
{
    public DbSet<Transaction> Transactions { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Transaction>(t =>
        {
            t.HasKey(x => x.Id);
            t.HasIndex(x => x.TransactionId).IsUnique(); // prevents duplicate transaction IDs
            t.Property(x => x.TransactionId).IsRequired().HasMaxLength(50);
            t.Property(x => x.CardNumberHash).IsRequired().HasMaxLength(64); // SHA-256 is always 64 hex chars
            t.Property(x => x.CardLast4).IsRequired().HasMaxLength(4);
            t.Property(x => x.LocationCode).IsRequired().HasMaxLength(20);
            t.Property(x => x.ProductName).IsRequired().HasMaxLength(100);
            t.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            t.Property(x => x.Status).HasConversion<string>(); // store as "Active" / "Revoked" / "Finalized" so the DB is readable
        });

        modelBuilder.Entity<AuditLog>(a =>
        {
            a.HasKey(x => x.Id);
            a.Property(x => x.ChangeType).IsRequired().HasMaxLength(30);
            a.Property(x => x.FieldName).HasMaxLength(50);
            a.Property(x => x.OldValue).HasMaxLength(500);
            a.Property(x => x.NewValue).HasMaxLength(500);
            a.HasOne(x => x.Transaction)
             .WithMany(x => x.AuditLogs)
             .HasForeignKey(x => x.TransactionDbId);
        });
    }
}

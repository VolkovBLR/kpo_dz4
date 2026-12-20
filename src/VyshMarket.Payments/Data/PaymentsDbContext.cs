using Microsoft.EntityFrameworkCore;
using VyshMarket.Messaging;

namespace VyshMarket.Payments.Data;

public sealed class Account
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public long BalanceCents { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? OrderId { get; set; }
    public long AmountCents { get; set; }
    public string Kind { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class PaymentDecision
{
    public Guid OrderId { get; set; }
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public long AmountCents { get; set; }
    public bool Success { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class PaymentsDbContext : DbContext
{
    public PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : base(options)
    {
    }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<PaymentDecision> PaymentDecisions => Set<PaymentDecision>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(entity =>
        {
            entity.ToTable("accounts");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.Property(x => x.BalanceCents).IsConcurrencyToken();
        });

        modelBuilder.Entity<LedgerEntry>(entity =>
        {
            entity.ToTable("ledger_entries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            entity.HasIndex(x => x.OrderId).IsUnique();
        });

        modelBuilder.Entity<PaymentDecision>(entity =>
        {
            entity.ToTable("payment_decisions");
            entity.HasKey(x => x.OrderId);
            entity.Property(x => x.Reason).HasMaxLength(64);
        });

        modelBuilder.ConfigureInbox();
        modelBuilder.ConfigureOutbox();
    }
}

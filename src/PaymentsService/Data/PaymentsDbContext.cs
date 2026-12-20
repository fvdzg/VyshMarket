using Microsoft.EntityFrameworkCore;
using VyshMarket.Common;

namespace PaymentsService.Data;

public class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options)
    : DbContext(options), IOutboxDbContext
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasIndex(a => a.UserId).IsUnique();
            entity.Property(a => a.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.HasKey(p => p.OrderId);
            entity.Property(p => p.OrderId).ValueGeneratedNever();
        });

        modelBuilder.Entity<InboxMessage>(entity =>
        {
            entity.HasKey(i => i.MessageId);
            entity.Property(i => i.MessageId).ValueGeneratedNever();
        });
    }
}
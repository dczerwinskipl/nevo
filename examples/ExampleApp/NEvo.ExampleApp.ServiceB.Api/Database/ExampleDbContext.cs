using Microsoft.EntityFrameworkCore;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.ExampleApp.ServiceB.Api.Database;

public class ExampleDbContext : DbContext, IInboxDbContext, IOutboxDbContext
{
    public DbSet<InboxProcessedHandler> InboxProcessedHandlers { get; set; }
    public DbSet<InboxProcessedMessage> InboxProcessedMessages { get; set; }
    public DbSet<OutboxMessage> OutboxMessages { get; set; }

    public ExampleDbContext(DbContextOptions<ExampleDbContext> options) : base(options)
    {

    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyInboxConfiguration();
        modelBuilder.ApplyOutboxConfiguration();
        ApplySqlServerClustering(modelBuilder);
    }

    // NEvo mappings are provider-agnostic; SQL Server specific physical layout is the consumer's choice.
    private static void ApplySqlServerClustering(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InboxProcessedMessage>(builder =>
        {
            builder.HasKey(x => x.MessageId).IsClustered(false);
            builder.HasIndex(x => x.ProcessedAt).IsClustered();
        });
        modelBuilder.Entity<InboxProcessedHandler>(builder =>
        {
            builder.HasKey(x => new { x.MessageId, x.HandlerKey }).IsClustered(false);
            builder.HasIndex(x => x.ProcessedAt).IsClustered();
        });
        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.HasKey(x => new { x.MessageId, x.Receiver }).IsClustered(false);
            builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
        });
    }
}

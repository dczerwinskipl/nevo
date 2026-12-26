using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Booking.ServiceHosting;

/// <summary>
/// The inbox and the outbox of a service. A monolith has neither: there a message is handled in the transaction of the one who
/// sends it.
/// </summary>
public sealed class MessagingDbContext(DbContextOptions<MessagingDbContext> options) : DbContext(options), IInboxDbContext, IOutboxDbContext
{
    public const string Schema = "nEvo";

    public DbSet<InboxProcessedMessage> InboxProcessedMessages => Set<InboxProcessedMessage>();

    public DbSet<InboxProcessedHandler> InboxProcessedHandlers => Set<InboxProcessedHandler>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyInboxConfiguration(Schema).ApplyOutboxConfiguration(Schema);
}

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class MessagingDesignTimeFactory : IDesignTimeDbContextFactory<MessagingDbContext>
{
    public MessagingDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<MessagingDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", MessagingDbContext.Schema))
            .Options);
}

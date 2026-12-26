using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class InboxOutboxModelTests : IDisposable
{
    private readonly SqliteInMemoryDatabase _database = new();

    public InboxOutboxModelTests()
    {
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task InboxRowsRoundTrip()
    {
        var messageId = Guid.NewGuid();
        var processedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        using (var context = CreateContext())
        {
            context.InboxProcessedMessages.Add(new InboxProcessedMessage(messageId, processedAt));
            context.InboxProcessedHandlers.Add(new InboxProcessedHandler(messageId, "handler", processedAt));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var message = await readContext.InboxProcessedMessages.SingleAsync();
        var handler = await readContext.InboxProcessedHandlers.SingleAsync();

        message.Should().BeEquivalentTo(new InboxProcessedMessage(messageId, processedAt));
        handler.Should().BeEquivalentTo(new InboxProcessedHandler(messageId, "handler", processedAt));
    }

    [Fact]
    public async Task OutboxRowsRoundTripWithLongHeadersInInsertionOrder()
    {
        var headers = new string('h', 4096);
        var first = new OutboxMessage(Guid.NewGuid(), "{}", "type", headers, "key", 0);
        var second = new OutboxMessage(Guid.NewGuid(), "{}", "type", headers, null, 0);
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(first);
            context.OutboxMessages.Add(second);
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var messages = await readContext.OutboxMessages.OrderBy(m => m.Order).ToListAsync();

        messages.Should().BeEquivalentTo([first, second], options => options.WithStrictOrdering());
    }

    [Fact]
    public void ModelHasNoProviderSpecificConfiguration()
    {
        using var context = CreateContext();
        var entityTypes = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToList();
        var annotatables = entityTypes.SelectMany(e => e.GetKeys().Cast<IReadOnlyAnnotatable>().Concat(e.GetIndexes()));

        annotatables.SelectMany(a => a.GetAnnotations()).Should().NotContain(a => a.Name == "SqlServer:Clustered");
        entityTypes.Should().HaveCount(3).And.OnlyContain(e => e.GetSchema() == "nEvo");

        var outbox = entityTypes.Single(e => e.ClrType == typeof(OutboxMessage));
        outbox.FindProperty(nameof(OutboxMessage.Headers))!.GetMaxLength().Should().BeNull();
        outbox.FindProperty(nameof(OutboxMessage.Order))!.ValueGenerated.Should().Be(ValueGenerated.Never);
        outbox.FindPrimaryKey()!.Properties.Select(p => p.Name).Should().Equal(nameof(OutboxMessage.MessageId), nameof(OutboxMessage.Receiver));
    }

    [Fact]
    public void PackageDoesNotReferenceSqlServer()
    {
        var references = typeof(IInboxDbContext).Assembly.GetReferencedAssemblies().Select(a => a.Name);

        references.Should().NotContain(name => name!.Contains("SqlServer"));
    }

    private MessagingTestDbContext CreateContext() => new(_database.CreateOptions<MessagingTestDbContext>());
}

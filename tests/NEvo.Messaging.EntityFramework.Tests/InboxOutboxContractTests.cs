using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class InboxOutboxContractTests : IDisposable
{
    private readonly SqliteInMemoryDatabase _database = new();

    public InboxOutboxContractTests()
    {
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Outbox_RoundTripsHeaders_AsJson()
    {
        var headers = new MessageContextHeaders { ["CorrelationId"] = "c-1", ["Custom"] = "v \"quoted\"" };
        var dto = new MessageEnvelopeDto(Guid.NewGuid(), "type", "payload", headers, "pk");

        using (var context = CreateContext())
        {
            (await new EntityFrameworkMessageOutbox(context).SaveMessageAsync(dto)).ExpectRight();
        }

        using var readContext = CreateContext();
        var stored = await readContext.OutboxMessages.SingleAsync();
        stored.Headers.Should().Contain("c-1");

        var read = (await new EntityFrameworkMessageOutbox(readContext).GetMessagesToPublishAsync(10)).ExpectRight();
        read.Should().ContainSingle();
        read[0].Headers.Should().BeEquivalentTo(headers);
        read[0].PartitionKey.Should().Be("pk");
        read[0].MessageId.Should().Be(dto.MessageId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Outbox_BlankLegacyHeaders_AreEmpty(string headers)
    {
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", headers, null, 0));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var read = (await new EntityFrameworkMessageOutbox(readContext).GetMessagesToPublishAsync(10)).ExpectRight();

        read.Should().ContainSingle().Which.Headers.Should().BeEmpty();
    }

    [Fact]
    public async Task Outbox_MalformedHeaders_ReturnLeft()
    {
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", "{not json", null, 0));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var result = await new EntityFrameworkMessageOutbox(readContext).GetMessagesToPublishAsync(10);

        result.ExpectLeft();
    }

    // F4: one malformed row hides the readable ones. This stays for GetMessagesToPublishAsync (C2); the repair of F4
    // skips such a row only in the new leasing of the outbox delivery.
    [Fact]
    public async Task Outbox_MalformedRow_FailsTheWholeBatch()
    {
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", "{}", null, 0));
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", "{not json", null, 0));
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", "{}", null, 0));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var result = await new EntityFrameworkMessageOutbox(readContext).GetMessagesToPublishAsync(10);

        result.ExpectLeft();
    }

    [Fact]
    public async Task Outbox_ReturnsOnlyCreated_InOrder_LimitedByCount_AndPartition()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToList();
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage(ids[0], "p", "t", "{}", null, 1));
            context.OutboxMessages.Add(new OutboxMessage(ids[1], "p", "t", "{}", null, 2) { Status = OutboxMessage.OutboxMessageStatus.Published });
            context.OutboxMessages.Add(new OutboxMessage(ids[2], "p", "t", "{}", null, 1));
            context.OutboxMessages.Add(new OutboxMessage(ids[3], "p", "t", "{}", null, 2));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var outbox = new EntityFrameworkMessageOutbox(readContext);

        (await outbox.GetMessagesToPublishAsync(10)).ExpectRight().Select(m => m.MessageId).Should().Equal(ids[0], ids[2], ids[3]);
        (await outbox.GetMessagesToPublishAsync(2)).ExpectRight().Select(m => m.MessageId).Should().Equal(ids[0], ids[2]);
        (await outbox.GetMessagesToPublishAsync(10, 2)).ExpectRight().Select(m => m.MessageId).Should().Equal(ids[3]);
    }

    [Fact]
    public async Task Inbox_DetectsProcessedMessagesAndHandlers()
    {
        var message = new StubMessage(Guid.NewGuid());
        var handler = new StubHandler("h1");
        var otherHandler = new StubHandler("h2");
        var messageContext = new MessageContext(new Dictionary<string, string>(), new ServiceCollection().BuildServiceProvider());

        using var context = CreateContext();
        var inbox = new EntityFrameworkMessageInbox(context);

        (await inbox.IsAlreadyProcessedAsync(message, messageContext)).ExpectRight().Should().BeFalse();
        (await inbox.RegisterProcessedAsync(message, messageContext)).ExpectRight();
        (await inbox.IsAlreadyProcessedAsync(message, messageContext)).ExpectRight().Should().BeTrue();

        (await inbox.IsAlreadyProcessedAsync(handler, message, messageContext)).ExpectRight().Should().BeFalse();
        (await inbox.RegisterProcessedAsync(handler, message, messageContext)).ExpectRight();
        (await inbox.IsAlreadyProcessedAsync(handler, message, messageContext)).ExpectRight().Should().BeTrue();
        (await inbox.IsAlreadyProcessedAsync(otherHandler, message, messageContext)).ExpectRight().Should().BeFalse();
    }

    [Fact]
    public void Registration_UsesTryAdd_AndResolves()
    {
        var services = new ServiceCollection();
        services.AddDbContext<MessagingTestDbContext>(o => o.UseSqlite("Data Source=:memory:"));
        var custom = new StubOutbox();
        services.AddScoped<IMessageOutbox>(_ => custom);

        services.AddEntityFrameworkInbox<MessagingTestDbContext>();
        services.AddEntityFrameworkOutbox<MessagingTestDbContext>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMessageInbox>().Should().BeOfType<EntityFrameworkMessageInbox>();
        scope.ServiceProvider.GetRequiredService<IInboxDbContext>().Should().BeOfType<MessagingTestDbContext>();
        scope.ServiceProvider.GetRequiredService<IMessageOutbox>().Should().BeSameAs(custom);
    }

    private sealed record StubMessage(Guid MessageId) : IMessage
    {
        public Guid Id => MessageId;
        public DateTime CreatedAt => DateTime.UtcNow;
    }

    private sealed class StubHandler(string key) : IMessageHandler
    {
        public MessageHandlerDescription HandlerDescription { get; } = new(key, typeof(object), typeof(IMessage), null);

        public Task<Either<Exception, object>> HandleAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubOutbox : IMessageOutbox
    {
        public Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int count, int? partition = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private MessagingTestDbContext CreateContext() => new(_database.CreateOptions<MessagingTestDbContext>());
}

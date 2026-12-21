using System.Text.Json;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class OutboxReservedHeadersTests : IDisposable
{
    private readonly SqliteInMemoryDatabase _database = new();

    public OutboxReservedHeadersTests()
    {
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Save_StripsReservedHeaders_BeforePersisting()
    {
        var headers = new MessageContextHeaders { ["Custom"] = "v", ["nevo-auth-Subject"] = "s", ["User-Context"] = "u" };
        var dto = new MessageEnvelopeDto(Guid.NewGuid(), "type", "payload", headers);

        using (var context = CreateContext())
        {
            (await new EntityFrameworkMessageOutbox(context).SaveMessageAsync(dto)).ExpectRight();
        }

        using var read = CreateContext();
        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>((await read.OutboxMessages.SingleAsync()).Headers!);
        stored.Should().BeEquivalentTo(new Dictionary<string, string> { ["Custom"] = "v" });
    }

    [Fact]
    public async Task Restore_StripsReservedHeaders_FromRowsPersistedEarlier()
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["Custom"] = "v", ["NEVO-AUTH-x"] = "x", ["user-context"] = "u",
        });
        using (var context = CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), "p", "t", json, null, 0));
            await context.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        var read = (await new EntityFrameworkMessageOutbox(readContext).GetMessagesToPublishAsync(10)).ExpectRight();

        read.Should().ContainSingle().Which.Headers.Should()
            .BeEquivalentTo(new Dictionary<string, string> { ["Custom"] = "v" });
    }

    private MessagingTestDbContext CreateContext() => new(_database.CreateOptions<MessagingTestDbContext>());
}

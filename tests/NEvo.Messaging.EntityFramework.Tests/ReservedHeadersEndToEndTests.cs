using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Dispatching.External;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Publishing.External;
using NEvo.Messaging.Transporting;
using NEvo.Messaging.Web;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.EntityFramework.Tests;

public record ReservedProbeCommand : Command;

public sealed class ReservedProbe
{
    public List<Dictionary<string, string>> Seen { get; } = [];
}

public sealed class ReservedProbeHandler(ReservedProbe probe) : ICommandHandler<ReservedProbeCommand>
{
    public Task<Either<Exception, Unit>> HandleAsync(ReservedProbeCommand message, IMessageContext context, CancellationToken cancellationToken)
    {
        lock (probe)
            probe.Seen.Add(new Dictionary<string, string>(context.Headers));
        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }
}

public sealed class NoAccessProvider : IAccessProvider
{
    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], [], null));
}

/// <summary>
/// Reserved-header scenarios end to end with authorization installed on the receiver: a real Kestrel receiver
/// (real /dispatch route, mapper, inbound policy and command handler), a sender using the registered REST dispatcher and the
/// EF outbox. The receiver would answer 403 (<c>DelegationRejectedException</c>) for any <c>nevo-auth-*</c> key it saw.
/// </summary>
public sealed class ReservedHeadersEndToEndTests : IAsyncLifetime, IDisposable
{
    private readonly SqliteInMemoryDatabase _database = new();
    private readonly ReservedProbe _probe = new();
    private WebApplication _receiver = null!;
    private ServiceProvider _sender = null!;

    public async Task InitializeAsync()
    {
        using (var context = CreateContext())
            context.Database.EnsureCreated();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        builder.Services.AddSingleton(_probe);
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddScoped<ReservedProbeHandler>();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(ReservedProbeHandler)));
        builder.Services.AddNevoAuthorization(b => b.UseAccessProvider<NoAccessProvider>().AddMessageAuthorization());
        _receiver = builder.Build();
        _receiver.MapMessagesEndpoints("");
        await _receiver.StartAsync();

        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddCommands();
        var address = new Uri(_receiver.Urls.First());
        services.AddRestMessageDispatcher(c => c.BaseAddress = address, typeof(ReservedProbeCommand));
        _sender = services.BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _receiver.DisposeAsync();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task R3_PreUpgradeOutboxRow_IsStrippedOnRestore_AndPublishedToAnAuthorizationEnabledReceiver()
    {
        using var scope = _sender.CreateScope();
        var message = new ReservedProbeCommand();
        var dto = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders { ["Custom"] = "v" })).ExpectRight();

        // A row persisted before reserved headers were stripped on save.
        using (var context = CreateContext())
        {
            await context.OutboxMessages.AddAsync(new OutboxMessage(dto.MessageId, dto.Payload, dto.MessageType,
                JsonSerializer.Serialize(new Dictionary<string, string> { ["Custom"] = "v", ["nevo-auth-Subject"] = "attacker", ["NEVO-AUTH-Actor"] = "x" }), null, 0));
            await context.SaveChangesAsync();
        }

        using var read = CreateContext();
        var pending = (await new EntityFrameworkMessageOutbox(read).GetMessagesToPublishAsync(10)).ExpectRight();
        pending.Should().ContainSingle();

        var published = await Factory(scope).CreateFor(message).DispatchAsync(pending[0], CancellationToken.None);

        published.ExpectRight();
        _probe.Seen.Should().ContainSingle().Which.Should().ContainKey("Custom").And.NotContainKey("nevo-auth-Subject");
        _probe.Seen[0].Keys.Should().NotContain(k => ReservedHeaders.IsReserved(k));
    }

    [Fact]
    public async Task R8_BothEgressPaths_FromTheSameDispatchContext_ReachTheReceiverWithoutReservedHeaders()
    {
        using var scope = _sender.CreateScope();
        var sp = scope.ServiceProvider;
        var context = new MessageContext(new Dictionary<string, string>
        {
            ["Custom"] = "v",
            ["nevo-auth-Subject"] = "s",
            ["NEVO-AUTH-Actor"] = "a",
        }, sp);
        var message = new ReservedProbeCommand();
        var mapper = sp.GetRequiredService<IMessageEnvelopeMapper>();

        // Path 1: direct REST dispatch strategy.
        var direct = await sp.GetServices<IExternalMessageDispatchStrategy>().OfType<RestExternalMessageDispatchStrategy>().Single()
            .DispatchAsync(message, context, CancellationToken.None);
        direct.ExpectRight();

        // Path 2: outbox publish strategy -> EF outbox -> publication through the REST client.
        using (var write = CreateContext())
            (await new OutboxMessagePublishStrategy(new EntityFrameworkMessageOutbox(write), mapper)
                .PublishAsync(message, context, CancellationToken.None)).ExpectRight();
        using var read = CreateContext();
        var pending = (await new EntityFrameworkMessageOutbox(read).GetMessagesToPublishAsync(10)).ExpectRight();
        pending.Should().ContainSingle();
        (await Factory(scope).CreateFor(message).DispatchAsync(pending[0], CancellationToken.None)).ExpectRight();

        _probe.Seen.Should().HaveCount(2);
        _probe.Seen.Should().OnlyContain(h => h.ContainsKey("Custom") && !h.Keys.Any(ReservedHeaders.IsReserved));
        context.Headers.Should().HaveCount(3); // the dispatching context is untouched
    }

    [Fact]
    public async Task Control_UnstrippedReservedHeader_IsRejectedByTheReceiver_BeforeProcessing()
    {
        using var scope = _sender.CreateScope();
        var message = new ReservedProbeCommand();
        var dto = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders { ["nevo-auth-Subject"] = "attacker" })).ExpectRight();

        var result = await Factory(scope).CreateFor(message).DispatchAsync(dto, CancellationToken.None);

        result.IsLeft.Should().BeTrue();
        _probe.Seen.Should().BeEmpty();
    }

    private static IRestMessageClientFactory Factory(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IRestMessageClientFactory>();

    private MessagingTestDbContext CreateContext() => new(_database.CreateOptions<MessagingTestDbContext>());
}

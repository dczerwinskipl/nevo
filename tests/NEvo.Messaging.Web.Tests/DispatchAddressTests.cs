using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web.Tests;

/// <summary>Where a sender sends and a receiver receives, over a real port.</summary>
public sealed class DispatchAddressTests
{
    public record Knock : Command;

    public class KnockHandler : ICommandHandler<Knock>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Knock command, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    [Theory]
    [InlineData("/custom/messages", "custom/messages/")]
    [InlineData("/api/messages", "api/messages/")]
    public async Task ExplicitPrefix_AndFullBaseAddress_ReachEachOther(string prefix, string path)
    {
        await using var receiver = await Receiver(app => app.MapMessagesEndpoints(prefix));

        await ShouldReach(new Uri(Root(receiver), path));
    }

    [Fact]
    public async Task ExplicitPrefix_OnAMountedHost_IsReachedByItsFullBaseAddress()
    {
        await using var receiver = await Receiver(app => app.MapGroup("/base").MapMessagesEndpoints("/custom"));

        await ShouldReach(new Uri(Root(receiver), "base/custom/"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Defaults_ReachEachOther_AtInternalMessages(bool configured)
    {
        await using var receiver = await Receiver(app =>
        {
            if (configured) app.MapMessagesEndpoints(o => o.RejectEventsWithoutHandler = true);
            else app.MapMessagesEndpoints();
        });
        using var http = new HttpClient { BaseAddress = Root(receiver) };

        await ShouldReach(MessagesEndpoint.AddressAt(Root(receiver)));
        (await http.PostAsJsonAsync("/internal/messages/dispatch", Envelope(receiver))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync("/api/messages/dispatch", Envelope(receiver))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("base")]
    [InlineData("base/")]
    public async Task Defaults_ReachAMountedHost_WithOrWithoutSlash(string basePath)
    {
        await using var receiver = await Receiver(app => app.MapGroup("/base").MapMessagesEndpoints());

        await ShouldReach(MessagesEndpoint.AddressAt(new Uri(Root(receiver), basePath)));
    }

    // The first step of an upgrade in steps.
    [Fact]
    public async Task BothPaths_MappedTogether_ReceiveFromOldAndNewSenders()
    {
        await using var receiver = await Receiver(app =>
        {
            app.MapMessagesEndpoints("/api/messages");
            app.MapMessagesEndpoints();
        });

        await ShouldReach(new Uri(Root(receiver), "api/messages/"));
        await ShouldReach(MessagesEndpoint.AddressAt(Root(receiver)));
    }

    [Theory]
    [InlineData("https://host", "https://host/internal/messages/")]
    [InlineData("https://host/", "https://host/internal/messages/")]
    [InlineData("http://host:8080", "http://host:8080/internal/messages/")]
    [InlineData("https://host/base", "https://host/base/internal/messages/")]
    [InlineData("https://host/base/", "https://host/base/internal/messages/")]
    public void AddressAt_AddsTheDefaultPrefix(string host, string address)
        => MessagesEndpoint.AddressAt(new Uri(host)).AbsoluteUri.Should().Be(address);

    [Theory]
    [InlineData("base/path")]
    [InlineData("https://host/?tenant=1")]
    [InlineData("https://host/#part")]
    public void AddressAt_RefusesWhatIsNoHost(string value)
    {
        var address = () => MessagesEndpoint.AddressAt(new Uri(value, UriKind.RelativeOrAbsolute));

        address.Should().Throw<ArgumentException>().WithMessage($"*{value}*");
    }

    [Theory]
    [InlineData("https://host/api/messages/")]
    [InlineData("https://host/api/messages")]
    [InlineData("https://host")]
    public void ConfiguredBaseAddress_IsNotChanged(string address)
    {
        var services = new ServiceCollection();
        services.AddRestMessageDispatcher(c =>
        {
            c.Name = "receiver";
            c.BaseAddress = new Uri(address);
        }, typeof(Knock));
        using var provider = services.BuildServiceProvider();

        var configured = provider.GetRequiredService<IOptionsMonitor<HttpClientServiceConfiguration>>().Get("receiver");
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("receiver");

        configured.BaseAddress.Should().Be(new Uri(address));
        client.BaseAddress.Should().Be(new Uri(address));
    }

    private static async Task<WebApplication> Receiver(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        Handlers(builder.Services);
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        return app;
    }

    private static Uri Root(WebApplication app) => new(app.Urls.First());

    private static MessageEnvelopeDto Envelope(WebApplication app)
        => app.Services.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(new Knock(), new MessageContextHeaders()))
            .Match(Right: dto => dto, Left: ex => throw ex);

    private static void Handlers(IServiceCollection services)
    {
        services.AddMessages();
        services.AddCommands();
        services.AddScoped<KnockHandler>();
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(KnockHandler)));
    }

    private static async Task ShouldReach(Uri address)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddCommands();
        services.AddRestMessageDispatcher(c =>
        {
            c.Name = "receiver";
            c.BaseAddress = address;
        }, typeof(Knock));
        await using var caller = services.BuildServiceProvider();
        using var scope = caller.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new Knock(), CancellationToken.None);

        result.IfLeft(error => throw new InvalidOperationException("The message did not arrive.", error));
    }
}

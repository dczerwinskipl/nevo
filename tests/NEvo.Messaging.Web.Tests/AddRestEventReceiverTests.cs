using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Outbox;

namespace NEvo.Messaging.Web.Tests;

public sealed class AddRestEventReceiverTests
{
    public record RoomReserved : Event;

    public record RoomReleased : Event;

    public record HoldRoom : Command;

    public record NotAMessage;

    [Fact]
    public async Task RegistersOneTransport_PerReceiverName()
    {
        using var host = Build(services =>
        {
            services.AddRestEventReceiver(o => o.Name = "availability", typeof(RoomReserved));
            services.AddRestEventReceiver(o => o.Name = "availability", typeof(RoomReleased));
            services.AddRestEventReceiver(o => o.Name = "rooms", typeof(RoomReleased));
        });

        await host.StartAsync();

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetServices<IOutboxTransport>().Select(t => t.Receiver)
            .Should().BeEquivalentTo("availability", "rooms");
    }

    [Theory]
    [InlineData(typeof(HoldRoom))]
    [InlineData(typeof(NotAMessage))]
    public async Task TheHostDoesNotStart_WhenATypeIsNotAnEvent(Type type)
    {
        using var host = Build(services => services.AddRestEventReceiver(o => o.Name = "availability", typeof(RoomReserved), type));

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message
            .Should().Contain("events only").And.Contain("availability").And.Contain(type.Name)
            .And.NotContain(nameof(RoomReserved));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void AReceiverWithoutAName_IsRefused(string name)
    {
        var add = () => new ServiceCollection().AddRestEventReceiver(o => o.Name = name, typeof(RoomReserved));

        add.Should().Throw<ArgumentException>();
    }

    private static IHost Build(Action<IServiceCollection> configure)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        configure(builder.Services);
        return builder.Build();
    }
}

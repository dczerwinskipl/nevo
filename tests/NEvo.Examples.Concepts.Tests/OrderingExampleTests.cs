using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using Shop.Ordering;
using Shop.Ordering.Contracts;
using Shop.Ordering.Domain;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The shop of <c>examples/Concepts/NEvo.Examples.Concepts/Ordering</c>: what each dispatch announces.</summary>
public sealed class OrderingExampleTests : IAsyncDisposable
{
    private static readonly Guid Customer = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly OrderLine Tea = new(Guid.Parse("00000000-0000-0000-0000-0000000000f1"), 2);
    private static readonly OrderLine Cups = new(Guid.Parse("00000000-0000-0000-0000-0000000000f2"), 6);
    private static readonly OrderLine Spoons = new(Guid.Parse("00000000-0000-0000-0000-0000000000f3"), 4);

    private readonly RecordingPublisher _published = new();
    private readonly ServiceProvider _provider;

    public OrderingExampleTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddOrdering();
        // These tests store nothing, so they have no transaction and nothing a check could look at.
        services.AddDomainEvents(options =>
        {
            options.RequireTransaction = false;
            options.RequireUndispatchedEventCheck = false;
        });
        services.Replace(ServiceDescriptor.Singleton<IEventPublisher>(_published));
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public async Task CancelOrder_PlacedOrder_AnnouncesTheCancellationAndTheReleasedGoods()
    {
        // Arrange
        var order = APlacedOrder();
        order.TakeEvents();
        order.Cancel().Should().BeRight();

        // Act
        await DispatchAsync(order);

        // Assert
        _published.Events.Should().HaveCount(2);
        _published.Events[0].Should().BeOfType<OrderWasCancelled>().Which.OrderId.Should().Be(order.Id);
        var released = _published.Events[1].Should().BeOfType<GoodsReleased>().Subject;
        released.OrderId.Should().Be(order.Id);
        released.Lines.Should().Equal(Line(Tea), Line(Cups));
    }

    [Fact]
    public async Task PlaceOrder_OrderWithTwoLines_AnnouncesOneEventWithBothLines()
    {
        // Arrange
        var order = APlacedOrder();

        // Act
        await DispatchAsync(order);

        // Assert
        var placed = _published.Events.Should().ContainSingle().Which.Should().BeOfType<OrderWasPlaced>().Subject;
        placed.OrderId.Should().Be(order.Id);
        placed.CustomerId.Should().Be(Customer);
        placed.Lines.Should().Equal(Line(Tea), Line(Cups));
    }

    [Fact]
    public async Task RemoveProduct_TwoProductsInOneDispatch_AnnouncesOneChangeWithTheLinesThatAreLeft()
    {
        // Arrange
        var order = APlacedOrder(Tea, Cups, Spoons);
        order.TakeEvents();
        order.RemoveProduct(Tea.Product).Should().BeRight();
        order.RemoveProduct(Spoons.Product).Should().BeRight();

        // Act
        await DispatchAsync(order);

        // Assert
        var changed = _published.Events.Should().ContainSingle().Which.Should().BeOfType<OrderWasChanged>().Subject;
        changed.OrderId.Should().Be(order.Id);
        changed.Lines.Should().Equal(Line(Cups));
    }

    [Fact]
    public async Task RemoveProduct_OrderCancelledInTheSameDispatch_AnnouncesNoChange()
    {
        // Arrange
        var order = APlacedOrder();
        order.TakeEvents();
        order.RemoveProduct(Tea.Product).Should().BeRight();
        order.Cancel().Should().BeRight();

        // Act
        await DispatchAsync(order);

        // Assert
        _published.Events.Should().HaveCount(2);
        _published.Events[0].Should().BeOfType<OrderWasCancelled>().Which.OrderId.Should().Be(order.Id);
        var released = _published.Events[1].Should().BeOfType<GoodsReleased>().Subject;
        released.OrderId.Should().Be(order.Id);
        released.Lines.Should().Equal(Line(Cups));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-0000000000f3", "order.product-not-ordered")]
    [InlineData("00000000-0000-0000-0000-0000000000f1", "order.without-lines")]
    public void RemoveProduct_NotOrderedOrTheOnlyOne_IsRefusedAndRaisesNothing(string product, string code)
    {
        // Arrange
        var order = APlacedOrder(Tea);
        order.TakeEvents();

        // Act
        var result = order.RemoveProduct(Guid.Parse(product));

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be(code);
        order.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void RemoveProduct_CancelledOrder_IsRefused()
    {
        // Arrange
        var order = APlacedOrder(Tea, Cups);
        order.Cancel().Should().BeRight();

        // Act
        var result = order.RemoveProduct(Tea.Product);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("order.cancelled");
    }

    [Fact]
    public async Task MoveStock_TwentyMovesInOneDispatch_AnnouncesOneSummary()
    {
        // Arrange
        var product = new Product(Guid.NewGuid());
        for (var i = 0; i < 20; i++)
        {
            product.Move(3).Should().BeRight();
        }

        // Act
        await DispatchAsync(product);

        // Assert
        var changed = _published.Events.Should().ContainSingle().Which.Should().BeOfType<StockLevelChanged>().Subject;
        changed.ProductId.Should().Be(product.Id);
        changed.Change.Should().Be(60);
        changed.NewLevel.Should().Be(60);
    }

    [Fact]
    public async Task MoveStock_MovesDispatchedSeparately_AnnouncesEachDispatch()
    {
        // Arrange
        var product = new Product(Guid.NewGuid());
        product.Move(10).Should().BeRight();

        // Act
        await DispatchAsync(product);
        product.Move(-4).Should().BeRight();
        await DispatchAsync(product);

        // Assert
        _published.Events.Cast<StockLevelChanged>().Select(e => (e.Change, e.NewLevel))
            .Should().Equal((10, 10), (-4, 6));
    }

    [Fact]
    public void PlaceOrder_WithoutLines_IsRefused()
    {
        // Arrange
        var lines = System.Array.Empty<OrderLine>();

        // Act
        var result = Order.Place(Guid.NewGuid(), Customer, lines);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("order.without-lines");
    }

    [Fact]
    public void PlaceOrder_LineWithoutQuantity_IsRefused()
    {
        // Arrange
        var lines = new[] { Tea with { Quantity = 0 } };

        // Act
        var result = Order.Place(Guid.NewGuid(), Customer, lines);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("order.quantity-not-positive");
    }

    [Fact]
    public void CancelOrder_CancelledOrder_IsRefused()
    {
        // Arrange
        var order = APlacedOrder();
        order.Cancel().Should().BeRight();

        // Act
        var result = order.Cancel();

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("order.cancelled");
    }

    [Fact]
    public void MoveStock_MoreThanThereIs_IsRefusedAndRaisesNothing()
    {
        // Arrange
        var product = new Product(Guid.NewGuid());

        // Act
        var result = product.Move(-1);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("stock.not-enough");
        product.DomainEvents.Should().BeEmpty();
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    private static OrderLineDto Line(OrderLine line) => new(line.Product, line.Quantity);

    private static Order APlacedOrder() => APlacedOrder(Tea, Cups);

    private static Order APlacedOrder(params OrderLine[] lines) =>
        Order.Place(Guid.NewGuid(), Customer, lines)
            .Match(Right: order => order, Left: refusal => throw new InvalidOperationException(refusal.Message));

    private async Task DispatchAsync(IDomainEventSource aggregate)
    {
        await using var scope = _provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>().DispatchAsync(aggregate, default);
        result.Should().BeRight();
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Events { get; } = [];

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Events.Add(@event);
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }
    }
}

internal static class OrderingTestExtensions
{
    /// <summary>Forgets what happened before the act of a test, as if it had been dispatched.</summary>
    public static void TakeEvents(this IDomainEventSource aggregate) => aggregate.TakeDomainEvents();
}

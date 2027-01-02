using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Exceptions;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Handling.Strategies;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Cqrs.Tests.Commands;

public sealed class CommandWithResultTests
{
    public sealed record CreateItem(string Name) : Command<CreatedItem>;
    public sealed record CreatedItem(Guid Id, string Name);

    public sealed record UnhandledResultCommand : Command<string>;
    public sealed record DuplicateResultCommand : Command<string>;
    public sealed record FailingResultCommand : Command<string>;
    public sealed record CancellableResultCommand : Command<string>;

    public sealed class CreateItemHandler : ICommandHandler<CreateItem, CreatedItem>
    {
        public static int InvocationCount;

        public Task<Either<Exception, CreatedItem>> HandleAsync(CreateItem command, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref InvocationCount);
            return Task.FromResult<Either<Exception, CreatedItem>>(new CreatedItem(command.Id, command.Name));
        }
    }

    public sealed class FirstDuplicateHandler : ICommandHandler<DuplicateResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(DuplicateResultCommand command, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("first");
    }

    public sealed class SecondDuplicateHandler : ICommandHandler<DuplicateResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(DuplicateResultCommand command, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("second");
    }

    public sealed class FailingResultHandler : ICommandHandler<FailingResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(FailingResultCommand command, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>(new MessageRefusedException("item.invalid", "Invalid item."));
    }

    public sealed class CancellableResultHandler(CancellationProbe probe) : ICommandHandler<CancellableResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(CancellableResultCommand command, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            probe.Observed = cancellationToken;
            return Task.FromResult<Either<Exception, string>>("done");
        }
    }

    public sealed class CancellationProbe
    {
        public CancellationToken Observed { get; set; }
    }

    private sealed class RecordingMiddleware(List<string> trace, string label)
        : IMessageProcessingMiddleware, IMessageProcessingHandlerMiddleware
    {
        public async Task<Either<Exception, object>> ExecuteAsync(
            IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            trace.Add($"message:{label}");
            return await next();
        }

        public async Task<Either<Exception, object>> ExecuteAsync(
            IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            trace.Add($"handler:{label}");
            return await next();
        }
    }

    [Fact]
    public void AddCommands_CalledTwice_RegistersCommandWithResultStrategyOnce()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddCommands();
        services.AddCommands();

        // Assert
        services.Count(d => d.ServiceType == typeof(IMessageProcessingStrategyWithResult)
                            && d.ImplementationType == typeof(CommandProcessingStrategy))
            .Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandRegisteredInExtractor_ReturnsTypedResult()
    {
        // Arrange
        var services = CreateBaseServices(typeof(CreateItemHandler));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        var command = new CreateItem("Desk");

        // Act
        var result = await dispatcher.DispatchAsync(command, CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be(new CreatedItem(command.Id, "Desk"));
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandDispatchedAsBaseCommand_RunsHandlerAndDropsResult()
    {
        // Arrange
        var services = CreateBaseServices(typeof(CreateItemHandler));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        Command command = new CreateItem("Chair");
        var before = CreateItemHandler.InvocationCount;

        // Act
        var result = await dispatcher.DispatchAsync(command, CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be(Unit.Default);
        CreateItemHandler.InvocationCount.Should().Be(before + 1);
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandWithNoHandler_ReturnsNoHandlerFoundException()
    {
        // Arrange
        var services = CreateBaseServices();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await dispatcher.DispatchAsync(new UnhandledResultCommand(), CancellationToken.None);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<NoHandlerFoundException>();
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandWithMultipleHandlers_ReturnsMoreThanOneHandlerFoundException()
    {
        // Arrange
        var services = CreateBaseServices(typeof(FirstDuplicateHandler), typeof(SecondDuplicateHandler));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await dispatcher.DispatchAsync(new DuplicateResultCommand(), CancellationToken.None);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MoreThanOneHandlerFoundException>();
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandHandlerReturnsLeft_PropagatesFailure()
    {
        // Arrange
        var services = CreateBaseServices(typeof(FailingResultHandler));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await dispatcher.DispatchAsync(new FailingResultCommand(), CancellationToken.None);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("item.invalid");
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandCancelled_PropagatesCancellationTokenToHandler()
    {
        // Arrange
        var probe = new CancellationProbe();
        var services = CreateBaseServices(typeof(CancellableResultHandler));
        services.AddSingleton(probe);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        using var cts = new CancellationTokenSource();

        // Act
        var result = await dispatcher.DispatchAsync(new CancellableResultCommand(), cts.Token);

        // Assert
        result.Should().BeRight().Which.Should().Be("done");
        probe.Observed.Should().Be(cts.Token);
    }

    [Fact]
    public void TransactionPolicyContributor_CommandWithResult_DefaultsToRequired()
    {
        // Arrange
        var contributor = new CommandTransactionPolicyContributor();
        var command = new CreateItem("Lamp");

        // Act
        var matched = contributor.TryGetDefaultPolicy(command, null, out var policy);

        // Assert
        matched.Should().BeTrue();
        policy.Propagation.Should().Be(TransactionPropagation.Required);
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandWithInboxEnabled_BypassesInbox()
    {
        // Arrange
        var inbox = new Mock<IMessageInbox>(MockBehavior.Strict);
        var services = CreateBaseServices(typeof(CreateItemHandler));
        services.AddSingleton(inbox.Object);
        services.AddInbox(o =>
        {
            o.EnableMessageLevel = true;
            o.EnableHandlerLevel = true;
            o.RequireTransaction = false;
        });
        await using var provider = services.BuildServiceProvider();
        var command = new CreateItem("Table");
        var before = CreateItemHandler.InvocationCount;

        // Act
        using var firstScope = provider.CreateScope();
        var first = await firstScope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
        using var secondScope = provider.CreateScope();
        var second = await secondScope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);

        // Assert
        first.Should().BeRight().Which.Should().Be(new CreatedItem(command.Id, "Table"));
        second.Should().BeRight().Which.Should().Be(new CreatedItem(command.Id, "Table"));
        CreateItemHandler.InvocationCount.Should().Be(before + 2);
        inbox.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandWithMiddlewares_RunsMessageAndHandlerMiddlewares()
    {
        // Arrange
        var trace = new List<string>();
        var services = CreateBaseServices(typeof(CreateItemHandler));
        services.AddSingleton(new RecordingMiddleware(trace, "custom"));
        services.AddMessageProcessingMiddleware<RecordingMiddleware>(MessageProcessingStage.Custom);
        services.AddMessageProcessingHandlerMiddleware<RecordingMiddleware>(MessageProcessingHandlerStage.Custom);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await dispatcher.DispatchAsync(new CreateItem("Shelf"), CancellationToken.None);

        // Assert
        result.Should().BeRight();
        trace.Should().Equal("message:custom", "handler:custom");
    }

    private static ServiceCollection CreateBaseServices(params Type[] handlerTypes)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddMessages();
        services.AddCommands();
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handlerType in handlerTypes)
            {
                o.Handlers.Add(handlerType);
            }
        });
        return services;
    }
}

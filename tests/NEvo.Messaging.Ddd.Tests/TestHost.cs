using Microsoft.Extensions.Logging;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Ddd.Tests;

[Transactional]
public record Act(Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> Body) : Command;

[Transactional(TransactionPropagation.Suppress)]
public record ActWithoutTransaction(Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> Body) : Command;

public sealed class ActHandler(IServiceProvider services) : ICommandHandler<Act>, ICommandHandler<ActWithoutTransaction>
{
    public Task<Either<Exception, Unit>> HandleAsync(Act command, IMessageContext context, CancellationToken cancellationToken)
        => command.Body(services, cancellationToken);

    public Task<Either<Exception, Unit>> HandleAsync(ActWithoutTransaction command, IMessageContext context, CancellationToken cancellationToken)
        => command.Body(services, cancellationToken);
}

public sealed class Transactions : ITransactionProvider
{
    public List<Boundary> Opened { get; } = [];

    public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        var boundary = new Boundary();
        Opened.Add(boundary);
        var result = await action(boundary, cancellationToken);
        boundary.State = result.IsRight && !boundary.IsRollbackOnly
            ? TransactionCompletionState.Committed
            : TransactionCompletionState.RolledBack;
        return result;
    }

    public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState) => false;

    public sealed class Boundary : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey => null;
        public System.Data.IsolationLevel? IsolationLevel => null;
        public bool IsRollbackOnly { get; private set; }
        public Exception? RollbackReason { get; private set; }
        public TransactionCompletionState State { get; set; }

        public void MarkRollbackOnly(Exception? reason = null)
        {
            IsRollbackOnly = true;
            RollbackReason ??= reason;
        }

        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default) => Script.Ok();
    }
}

public sealed class Setup
{
    public static readonly Type[] DefaultHandlers = [typeof(First), typeof(Second), typeof(OnCancelled), typeof(OnAnnounced)];

    public Type[] Handlers { get; set; } = DefaultHandlers;

    /// <summary>False: a host without any transaction support.</summary>
    public bool Transactional { get; set; } = true;

    /// <summary>Null: the dispatcher alone, as event sourcing registers it.</summary>
    public Action<DomainEventOptions>? Options { get; set; } = o => o.RequireUndispatchedEventCheck = false;

    public bool DomainEvents { get; set; } = true;

    /// <summary>False: a host without the mapper of Room.</summary>
    public bool DefaultMapper { get; set; } = true;

    public Action<EventProcessingOptions>? Events { get; set; }

    public Action<TransactionalMessagingOptions>? Messaging { get; set; }

    public Action<IServiceCollection>? Services { get; set; }

    public void Apply(IServiceCollection services, Script script, Transactions transactions)
    {
        services.AddLogging(logging => logging.ClearProviders());
        services.AddSingleton(script);
        services.AddMessages();
        services.AddCommands();
        services.AddEvents(Events);
        if (Transactional)
        {
            services.AddSingleton<ITransactionProvider>(transactions);
            services.AddTransactionalMessaging(Messaging);
        }

        if (DomainEvents)
        {
            services.AddDomainEvents(Options);
        }
        else
        {
            services.AddDomainEventDispatching();
        }

        if (DefaultMapper)
        {
            services.AddIntegrationEventMapper<Room, RoomMapper>();
        }

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(ActHandler));
            foreach (var handler in Handlers)
            {
                o.Handlers.Add(handler);
            }
        });
        Services?.Invoke(services);
    }
}

/// <summary>The real pipeline, without a Generic Host.</summary>
public sealed class TestHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    public TestHost(Action<Setup>? configure = null)
    {
        var setup = new Setup();
        configure?.Invoke(setup);
        var services = new ServiceCollection();
        setup.Apply(services, Script, Transactions);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public Script Script { get; } = new();

    public Transactions Transactions { get; } = new();

    /// <summary>Runs the body as the handler of a command, which is in a transaction unless the test says otherwise.</summary>
    public async Task<Either<Exception, Unit>> Command(
        Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> body,
        bool transaction = true,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IMessageContextProvider>().CreateContext();
        scope.ServiceProvider.GetRequiredService<IMessageContextAccessor>().MessageContext = context;
        IMessage command = transaction ? new Act(body) : new ActWithoutTransaction(body);
        return await scope.ServiceProvider.GetRequiredService<IMessageProcessor>()
            .ProcessMessageAsync(command, context, cancellationToken);
    }

    /// <summary>A command that dispatches the aggregate and returns what the dispatch returned.</summary>
    public Task<Either<Exception, Unit>> Dispatch(Room room, bool transaction = true, CancellationToken cancellationToken = default)
        => Command((services, token) => services.Dispatcher().DispatchAsync(room, token), transaction, cancellationToken);

    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}

public static class TestExtensions
{
    public static IDomainEventDispatcher Dispatcher(this IServiceProvider services)
        => services.GetRequiredService<IDomainEventDispatcher>();

    public static Exception Error(this Either<Exception, Unit> result)
        => result.Match(Right: _ => throw new InvalidOperationException("The result is not an error."), Left: error => error);
}

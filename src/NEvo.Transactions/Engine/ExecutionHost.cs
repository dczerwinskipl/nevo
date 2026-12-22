using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;

namespace NEvo.Transactions.Engine;

/// <summary>
/// How the engine runs a unit of work: in place, in the scope that owns a joined transaction, or in a fresh DI scope
/// (isolation and retry attempts). Messaging implements it with a child message context; direct execution with a DI scope.
/// </summary>
internal abstract class ExecutionHost<T>
{
    /// <summary>The DI scope the unit runs in.</summary>
    public abstract IServiceProvider Services { get; }

    /// <summary>Runs the unit in <see cref="Services"/>.</summary>
    public abstract Task<Either<Exception, T>> RunAsync(CancellationToken cancellationToken);

    /// <summary>Runs the unit as a participant of <paramref name="owner"/>'s transaction.</summary>
    public virtual Task<Either<Exception, T>> RunJoinedAsync(TransactionHolder owner, CancellationToken cancellationToken)
        => RunAsync(cancellationToken);

    /// <summary>Creates a fresh DI scope and runs <paramref name="body"/> with a host bound to it.</summary>
    public abstract Task<Either<Exception, T>> RunInNewScopeAsync(
        Func<ExecutionHost<T>, Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken);
}

/// <summary>A closure: always in the caller's DI scope.</summary>
internal sealed class ClosureExecutionHost<T>(
    IServiceProvider services,
    Func<CancellationToken, Task<Either<Exception, T>>> work) : ExecutionHost<T>
{
    public override IServiceProvider Services { get; } = Check.Null(services);

    public override async Task<Either<Exception, T>> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var binding = AmbientScopeBinding.Bind(Services);
            return await work(cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    public override Task<Either<Exception, T>> RunInNewScopeAsync(
        Func<ExecutionHost<T>, Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken)
        => throw new InvalidOperationException("A closure runs in the caller's DI scope and is never isolated or retried.");
}

/// <summary>
/// A service-resolved unit: <typeparamref name="TService"/> comes from the scope the engine chose, and integrations bind their
/// ambient state (the message context) to that scope while the unit runs (<see cref="IAmbientScopeBinder"/>).
/// </summary>
internal sealed class ServiceResolvedExecutionHost<TService, T>(
    IServiceProvider services,
    Func<TService, CancellationToken, Task<Either<Exception, T>>> work) : ExecutionHost<T>
    where TService : notnull
{
    public override IServiceProvider Services { get; } = Check.Null(services);

    public override Task<Either<Exception, T>> RunAsync(CancellationToken cancellationToken)
        => InvokeAsync(Services, cancellationToken);

    public override Task<Either<Exception, T>> RunJoinedAsync(TransactionHolder owner, CancellationToken cancellationToken)
        => InvokeAsync(owner.Services ?? Services, cancellationToken);

    public override async Task<Either<Exception, T>> RunInNewScopeAsync(
        Func<ExecutionHost<T>, Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken)
    {
        await using var scope = Services.CreateAsyncScope();
        return await body(new ServiceResolvedExecutionHost<TService, T>(scope.ServiceProvider, work));
    }

    private async Task<Either<Exception, T>> InvokeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            using var binding = AmbientScopeBinding.Bind(services);
            return await work(services.GetRequiredService<TService>(), cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

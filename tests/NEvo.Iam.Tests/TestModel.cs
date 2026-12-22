using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Iam.Guards;
using NEvo.Messaging.Audit;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

public sealed class TestRole
{
    public string Id { get; set; } = default!;

    public string Name { get; set; } = default!;
}

public sealed class TestGrant
{
    public Guid Id { get; set; }

    public string RoleId { get; set; } = default!;

    public string Permission { get; set; } = default!;
}

/// <summary>Protocol state (like an OpenIddict token): annotated, so the protocol exemption admits it under the protocol scope.</summary>
public sealed class TestToken
{
    public Guid Id { get; set; }

    public string Value { get; set; } = default!;
}

public sealed class TestExtra
{
    public Guid Id { get; set; }
}

internal sealed class TestModelContributor : IIamModelContributor
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TestRole>(e =>
        {
            e.ToTable("Roles");
            e.HasKey(r => r.Id);
        });
        modelBuilder.Entity<TestGrant>(e =>
        {
            e.ToTable("Grants");
            e.HasKey(g => g.Id);
        });
        modelBuilder.Entity<TestToken>(e =>
        {
            e.ToTable("Tokens");
            e.HasKey(t => t.Id);
            e.HasAnnotation(IamModelAnnotations.ProtocolState, true);
        });
    }
}

internal sealed class ExtraModelContributor : IIamModelContributor
{
    public void Configure(ModelBuilder modelBuilder) => modelBuilder.Entity<TestExtra>(e => e.ToTable("Extras"));
}

/// <summary>What a test IAM handler does: its DI scope, IAM context, audit log and dispatcher.</summary>
public sealed record WorkScope(
    IamDbContext Db,
    IAuditLog Audit,
    ICommandDispatcher Dispatcher,
    IServiceProvider Services,
    IMessageContext Context,
    CancellationToken Token)
{
    /// <summary>The OperationId of the innermost open IAM operation (this handler's own).</summary>
    public Guid OperationId => Audit.Current.Match(c => c.OperationId, () => throw new InvalidOperationException("No open audited operation."));

    /// <summary>The explicit event of the current operation; <paramref name="action"/> is the record's action.</summary>
    public void Record(string action = "test.audit")
        => Audit.Record(new AuditEvent(action));

    public void AddRole(string id, string name = "role") => Db.Add(new TestRole { Id = id, Name = name });

    public void AddGrant(string roleId, string permission = "test.read") => Db.Add(new TestGrant { Id = Guid.NewGuid(), RoleId = roleId, Permission = permission });

    public async Task<Either<Exception, Unit>> Save()
    {
        await Db.SaveChangesAsync(Token);
        return Unit.Default;
    }

    public TestRole Role(string id) => Db.Set<TestRole>().Single(r => r.Id == id);

    public Task<Either<Exception, Unit>> Dispatch(Command command) => Dispatcher.DispatchAsync(command, Token);
}

public delegate Task<Either<Exception, Unit>> Step(WorkScope scope);

/// <summary>Required on "nevo-iam", no retry.</summary>
public sealed record Work(Step Run) : Command;

/// <summary>Required on "nevo-iam", message retry enabled.</summary>
public sealed record RetryWork(Step Run) : Command;

/// <summary>RequiresNew on "nevo-iam": an isolated boundary when an outer transaction is active.</summary>
public sealed record IsolatedWork(Step Run) : Command;

/// <summary>Supports on "nevo-iam": runs without a transaction when none is active.</summary>
public sealed record LooseWork(Step Run) : Command;

/// <summary>Parallel event with two IAM handlers, each RequiresNew on "nevo-iam".</summary>
public sealed record SiblingsHappened(Step First, Step Second) : Event;

/// <summary>An IAM handler on another store (rejected configuration 4).</summary>
public sealed record ForeignWork : Command;

public abstract class WorkHandlerBase(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
{
    protected Task<Either<Exception, Unit>> Run(Step step, IMessageContext context, CancellationToken token)
        => step(new WorkScope(db, audit, dispatcher, services, context, token));
}

[Audited("test.work")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
public sealed class WorkHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), ICommandHandler<Work>
{
    public Task<Either<Exception, Unit>> HandleAsync(Work message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.Run, messageContext, cancellationToken);
}

[Audited("test.retry-work")]
[Transactional(StoreKey = IamPersistence.StoreKey, Retry = TransactionRetryMode.Enabled)]
public sealed class RetryWorkHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), ICommandHandler<RetryWork>
{
    public Task<Either<Exception, Unit>> HandleAsync(RetryWork message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.Run, messageContext, cancellationToken);
}

[Audited("test.isolated-work")]
[Transactional(TransactionPropagation.RequiresNew, StoreKey = IamPersistence.StoreKey)]
public sealed class IsolatedWorkHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), ICommandHandler<IsolatedWork>
{
    public Task<Either<Exception, Unit>> HandleAsync(IsolatedWork message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.Run, messageContext, cancellationToken);
}

[Transactional(TransactionPropagation.Supports, StoreKey = IamPersistence.StoreKey)]
public sealed class LooseWorkHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), ICommandHandler<LooseWork>
{
    public Task<Either<Exception, Unit>> HandleAsync(LooseWork message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.Run, messageContext, cancellationToken);
}

[Audited("test.first-sibling")]
[Transactional(TransactionPropagation.RequiresNew, StoreKey = IamPersistence.StoreKey)]
public sealed class FirstSiblingHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), IEventHandler<SiblingsHappened>
{
    public Task<Either<Exception, Unit>> HandleAsync(SiblingsHappened message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.First, messageContext, cancellationToken);
}

[Audited("test.second-sibling")]
[Transactional(TransactionPropagation.RequiresNew, StoreKey = IamPersistence.StoreKey)]
public sealed class SecondSiblingHandler(IamDbContext db, IAuditLog audit, ICommandDispatcher dispatcher, IServiceProvider services)
    : WorkHandlerBase(db, audit, dispatcher, services), IEventHandler<SiblingsHappened>
{
    public Task<Either<Exception, Unit>> HandleAsync(SiblingsHappened message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Run(message.Second, messageContext, cancellationToken);
}

[Transactional(StoreKey = "business")]
public sealed class ForeignWorkHandler : ICommandHandler<ForeignWork>
{
    public Task<Either<Exception, Unit>> HandleAsync(ForeignWork message, IMessageContext messageContext, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
}

internal static class TestHandlers
{
    public static readonly Type[] All =
        [typeof(WorkHandler), typeof(RetryWorkHandler), typeof(IsolatedWorkHandler), typeof(LooseWorkHandler), typeof(FirstSiblingHandler), typeof(SecondSiblingHandler)];

    /// <summary>The IAM handlers: audited operations on store "nevo-iam" (the Supports handler is no audited operation).</summary>
    public static readonly Type[] Audited =
        [typeof(WorkHandler), typeof(RetryWorkHandler), typeof(IsolatedWorkHandler), typeof(FirstSiblingHandler), typeof(SecondSiblingHandler)];

    public static Task<Either<Exception, Unit>> Ok() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    public static Task<Either<Exception, Unit>> Fail(Exception error) => Task.FromResult<Either<Exception, Unit>>(error);
}

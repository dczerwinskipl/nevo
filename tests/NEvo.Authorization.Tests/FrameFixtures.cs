using NEvo.Authorization.Extensibility;
using FluentAssertions;
using LanguageExt;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>When set, every read of the clock advances it afterwards (time passes between two checks of one operation).</summary>
    public TimeSpan Tick { get; set; }

    public override DateTimeOffset GetUtcNow()
    {
        var now = _now;
        _now += Tick;
        return now;
    }

    public void Advance(TimeSpan by) => _now += by;
}

public sealed record Invoice(Guid CompanyId, decimal Amount, string Owner = "nobody", bool Locked = false, IReadOnlyList<string>? Tags = null);

public sealed class InvoiceBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
        => bindings.For<Invoice>()
            .Dimension(InvoiceScopes.Company, i => i.CompanyId)
            .Condition<ApproveInvoices>((i, ctx) => i.Amount < 1000 && i.Owner != ctx.Effective.Id)
            .Condition<ExportReports>((i, ctx) => i.Amount < 1000)
            .PointOnlyCondition<ReadInvoices, NotLockedCondition>()
            .PointOnlyCondition<InternalAudit, NotLockedCondition>();
}

public sealed class NotLockedCondition : IPointCondition<Invoice>
{
    public Task<Either<Exception, bool>> EvaluateAsync(Invoice resource, ConditionContext context, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, bool>>(!resource.Locked);
}

/// <summary>Provider with controllable grants, failure, latency and call counting.</summary>
internal sealed class ControlledProvider : IAccessProvider
{
    private int _calls;

    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public int Calls => Volatile.Read(ref _calls);

    public Func<ExecutionIdentity, IReadOnlyList<Grant>> Grants { get; set; } = _ => [];

    public bool Down { get; set; }

    public bool Throws { get; set; }

    public Task? Gate { get; set; }

    public bool IgnoreCancellation { get; set; }

    public Action? OnCancel { get; set; }

    public async Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (OnCancel is { } onCancel)
            cancellationToken.Register(onCancel);
        if (Gate is { } gate)
            await (IgnoreCancellation ? gate : gate.WaitAsync(cancellationToken));
        if (!IgnoreCancellation)
            cancellationToken.ThrowIfCancellationRequested();
        if (Throws)
            throw new InvalidOperationException("boom");
        if (Down)
            return new Exception("provider down");
        return new AccessSource([], [], Grants(request.Identity), "r" + Calls);
    }
}

internal sealed class TestIdentitySource(ExecutionIdentity? identity) : IExecutionIdentitySource
{
    public int Priority => 0;

    public Option<ExecutionIdentity> TryGetIdentity() => identity is null ? Option<ExecutionIdentity>.None : Option<ExecutionIdentity>.Some(identity);
}

internal sealed class Harness : IDisposable
{
    public static readonly Principal Anna = new(PrincipalKind.User, "anna");
    public static readonly Principal Ben = new(PrincipalKind.User, "ben");

    public Harness(Action<NevoAuthorizationBuilder>? configure = null, ExecutionIdentity? rootIdentity = null, bool useControlledProvider = true)
    {
        Time = new FakeTime();
        Provider = new ControlledProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Time);
        if (rootIdentity is not null)
            services.AddSingleton<IExecutionIdentitySource>(new TestIdentitySource(rootIdentity));
        if (useControlledProvider)
            services.AddSingleton<IAccessProvider>(Provider);
        services.AddNevoAuthorization(b =>
        {
            b.AddPermission<ReadInvoices>().AddPermission<UpdateInvoices>().AddPermission<ApproveInvoices>()
                .AddPermission<ExportReports>().AddPermission<InternalAudit>().AddScopeBindings<InvoiceBindings>();
            configure?.Invoke(b);
        });
        Root = services.BuildServiceProvider();
        Scope = Root.CreateScope();
    }

    public FakeTime Time { get; }

    public ControlledProvider Provider { get; }

    public ServiceProvider Root { get; }

    public IServiceScope Scope { get; }

    public IAuthorizer Authorizer => Scope.ServiceProvider.GetRequiredService<IAuthorizer>();

    public IExecutionIdentityScope Frames => Root.GetRequiredService<IExecutionIdentityScope>();

    public static ExecutionIdentity Identity(Principal principal) => ExecutionIdentity.For(principal);

    public static Grant GrantFor<T>(params Guid[] companies) where T : IPermissionDefinition
        => new(Id<T>(), C((InvoiceScopes.Company.Id, Values(companies))));

    public static Grant GrantUnrestricted<T>() where T : IPermissionDefinition
        => new(Id<T>(), C((InvoiceScopes.Company.Id, Unrestricted)));

    public void Dispose()
    {
        Scope.Dispose();
        Root.Dispose();
    }
}

internal static class EitherAssert
{
    public static T Right<T>(this Either<Exception, T> either)
    {
        either.IsRight.Should().BeTrue(either.Match(Right: _ => "", Left: e => e.ToString()));
        return either.Match(Right: v => v, Left: _ => throw new InvalidOperationException());
    }

    public static Exception Left<T>(this Either<Exception, T> either)
    {
        either.IsLeft.Should().BeTrue("expected a Left");
        return either.Match(Right: _ => throw new InvalidOperationException(), Left: e => e);
    }
}

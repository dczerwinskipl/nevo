using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Messaging.Context;

namespace NEvo.Ddd.EventSourcing.Tests.Deciding;

// A decision method may declare additional, DI-resolved parameters after the command,
// resolved per-invocation from the current message-context scope — for both the
// static-creation and instance-on-existing-state discovery shapes — while an
// unresolvable type or a misplaced command parameter fail clearly instead of silently.
public class AggregateDeciderParameterInjectionTests : IDisposable
{
    // MessageContextAccessor's AsyncLocal-backed storage is process-wide (static, by
    // design — see MessageContextAccessor.cs), so a scope entered here must be cleared
    // afterward or it can leak into an unrelated test's own ambient message context.
    private readonly List<MessageContextAccessor> _accessors = [];
    private readonly TestIdentitySource IdentitySource = new();

    public void Dispose()
    {
        foreach (var accessor in _accessors)
        {
            accessor.MessageContext = null;
        }
    }

    private (AggregateDecider Decider, ServiceProvider RootProvider, MessageContextAccessor Accessor) CreateDecider(Type aggregateType)
    {
        var accessor = new MessageContextAccessor();
        _accessors.Add(accessor);
        var services = new ServiceCollection();
        // Registered so a scoped capability resolved from within the current message
        // scope (e.g. CurrentIdentity) can itself depend on IMessageContextAccessor,
        // exactly as it does in production DI — singleton, matching its ambient,
        // AsyncLocal-backed lifetime, not scoped.
        services.AddSingleton<IMessageContextAccessor>(accessor);
        services.AddScoped<IParameterInjectionDependency, ParameterInjectionDependency>();
        services.AddScoped<IActivationThrowingDependency>(_ => throw new InvalidOperationException("Activation always fails for this test dependency."));
        services.AddSingleton<IExecutionIdentitySource>(IdentitySource);
        services.AddSingleton<IAccessProvider, NoAccessProvider>();
        services.AddNevoAuthorization(_ => { });
        var rootProvider = services.BuildServiceProvider();

        var configuration = new AggregateExtractorConfiguration { AggregateTypes = { aggregateType } };
        var deciderProvider = new AggregateDeciderProvider(Options.Create(configuration));
        var decider = new AggregateDecider(deciderProvider, accessor);
        return (decider, rootProvider, accessor);
    }

    private static void EnterScope(MessageContextAccessor accessor, IServiceProvider scopedProvider)
        => accessor.MessageContext = new MessageContext(new Dictionary<string, string>(), scopedProvider);

    [Fact]
    public async Task DecideAsync_StaticCreationMethodWithAdditionalParameter_ResolvesDependencyFromCurrentScope()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var expected = scope.ServiceProvider.GetRequiredService<IParameterInjectionDependency>();

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.None,
            new CreateParameterInjectingAggregate(Guid.NewGuid()),
            CancellationToken.None);

        var created = result.Should().BeRight().Which.Should().ContainSingle().Which;
        created.Should().BeOfType<ParameterInjectingAggregateCreated>()
            .Which.ResolvedDependencyValue.Should().Be(expected.Value);
    }

    [Fact]
    public async Task DecideAsync_InstanceMethodWithAdditionalParameter_ResolvesDependencyFromCurrentScope()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var expected = scope.ServiceProvider.GetRequiredService<IParameterInjectionDependency>();
        var id = Guid.NewGuid();

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(new ParameterInjectingAggregate(id)),
            new MutateParameterInjectingAggregate(id),
            CancellationToken.None);

        var mutated = result.Should().BeRight().Which.Should().ContainSingle().Which;
        mutated.Should().BeOfType<ParameterInjectingAggregateMutated>()
            .Which.ResolvedDependencyValue.Should().Be(expected.Value);
    }

    [Fact]
    public async Task DecideAsync_StaticCreationMethod_ResolvesDifferentValuePerInvocationScope()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));

        using var firstScope = rootProvider.CreateScope();
        EnterScope(accessor, firstScope.ServiceProvider);
        var firstResult = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.None,
            new CreateParameterInjectingAggregate(Guid.NewGuid()),
            CancellationToken.None);

        using var secondScope = rootProvider.CreateScope();
        EnterScope(accessor, secondScope.ServiceProvider);
        var secondResult = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.None,
            new CreateParameterInjectingAggregate(Guid.NewGuid()),
            CancellationToken.None);

        var firstValue = ((ParameterInjectingAggregateCreated)firstResult.Should().BeRight().Which.Single()).ResolvedDependencyValue;
        var secondValue = ((ParameterInjectingAggregateCreated)secondResult.Should().BeRight().Which.Single()).ResolvedDependencyValue;

        firstValue.Should().NotBe(secondValue);
    }

    [Fact]
    public async Task DecideAsync_InstanceMethod_ResolvesDifferentValuePerInvocationScope()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        var id = Guid.NewGuid();
        var aggregate = new ParameterInjectingAggregate(id);

        using var firstScope = rootProvider.CreateScope();
        EnterScope(accessor, firstScope.ServiceProvider);
        var firstResult = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(aggregate),
            new MutateParameterInjectingAggregate(id),
            CancellationToken.None);

        using var secondScope = rootProvider.CreateScope();
        EnterScope(accessor, secondScope.ServiceProvider);
        var secondResult = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(aggregate),
            new MutateParameterInjectingAggregate(id),
            CancellationToken.None);

        var firstValue = ((ParameterInjectingAggregateMutated)firstResult.Should().BeRight().Which.Single()).ResolvedDependencyValue;
        var secondValue = ((ParameterInjectingAggregateMutated)secondResult.Should().BeRight().Which.Single()).ResolvedDependencyValue;

        firstValue.Should().NotBe(secondValue);
    }

    [Fact]
    public async Task DecideAsync_UnregisteredAdditionalParameterType_FailsWithSpecificError()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var id = Guid.NewGuid();

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(new ParameterInjectingAggregate(id)),
            new MutateParameterInjectingAggregateWithUnresolvedDependency(id),
            CancellationToken.None);

        result.Should().BeLeft().Which
            .Should().BeOfType<DecisionMethodParameterResolutionException>().Which
            .Message.Should()
            .Contain(nameof(ParameterInjectingAggregate.MutateWithUnresolvedDependency))
            .And.Contain(nameof(IUnregisteredParameterInjectionDependency));
    }

    // Proves DI activation failures (the registered type's own construction throwing) are
    // caught and represented the same way an unregistered type is — not an uncontrolled
    // exception escaping DI/reflection — with the original exception preserved.
    [Fact]
    public async Task DecideAsync_DependencyActivationThrows_FailsWithSpecificErrorPreservingTheOriginalException()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var id = Guid.NewGuid();

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(new ParameterInjectingAggregate(id)),
            new MutateParameterInjectingAggregateWithActivationThrowingDependency(id),
            CancellationToken.None);

        var error = result.Should().BeLeft().Which.Should().BeOfType<DecisionMethodParameterResolutionException>().Which;
        error.Message.Should()
            .Contain(nameof(ParameterInjectingAggregate.MutateWithActivationThrowingDependency))
            .And.Contain(nameof(IActivationThrowingDependency));
        error.InnerException.Should().NotBeNull();
    }

    // ICurrentIdentity is the real-world case a required contextual capability that
    // resolves as a type but has no current value must satisfy: CurrentIdentity validates
    // identity availability during its own construction, so DI activation itself throws and
    // the decision method is never entered — proven here by the invocation counter
    // staying at zero and no event being produced, not merely by the Left's shape.
    [Fact]
    public async Task DecideAsync_RequiredCurrentIdentityUnavailableAtActivation_FailsBeforeInvocation()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var id = Guid.NewGuid();
        var aggregate = new ParameterInjectingAggregate(id);

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(aggregate),
            new MutateParameterInjectingAggregateWithCurrentIdentity(id),
            CancellationToken.None);

        var error = result.Should().BeLeft().Which.Should().BeOfType<DecisionMethodParameterResolutionException>().Which;
        error.Message.Should()
            .Contain(nameof(ParameterInjectingAggregate.MutateWithCurrentIdentity))
            .And.Contain(nameof(ICurrentIdentity));
        error.InnerException.Should().NotBeNull();
        ExceptionChain(error.InnerException!).Should().Contain(e => e is IdentityUnavailableException);
        aggregate.MutateWithCurrentIdentityInvocationCount.Should().Be(0);

        static IEnumerable<Exception> ExceptionChain(Exception exception)
        {
            for (var current = exception; current is not null; current = current.InnerException)
            {
                yield return current;
            }
        }
    }

    [Fact]
    public async Task DecideAsync_RequiredCurrentIdentityAvailable_InjectsTheEstablishedIdentity()
    {
        var (decider, rootProvider, accessor) = CreateDecider(typeof(ParameterInjectingAggregate));
        var id = Guid.NewGuid();
        IdentitySource.Identity = ExecutionIdentity.For(new Principal(PrincipalKind.User, id.ToString()));
        using var scope = rootProvider.CreateScope();
        EnterScope(accessor, scope.ServiceProvider);
        var aggregate = new ParameterInjectingAggregate(Guid.NewGuid());

        var result = await decider.DecideAsync<ParameterInjectingAggregate, Guid>(
            Option<ParameterInjectingAggregate>.Some(aggregate),
            new MutateParameterInjectingAggregateWithCurrentIdentity(aggregate.Id),
            CancellationToken.None);

        var events = result.Should().BeRight().Which.ToList();
        events.Should().ContainSingle().Which.Should().BeOfType<ParameterInjectingAggregateMutated>()
            .Which.ResolvedDependencyValue.Should().Be(id);
        aggregate.MutateWithCurrentIdentityInvocationCount.Should().Be(1);
    }

    [Fact]
    public void ExtractDeciders_CommandParameterNotFirst_ThrowsWithASpecificMessage()
    {
        Action act = () => AggregateDeciderExtractor.ExtractDeciders(typeof(MisplacedCommandParameterAggregate)).ToList();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{nameof(MisplacedCommandParameterAggregate.Create)}*")
            .WithMessage("*first parameter*");
    }

    private sealed class TestIdentitySource : IExecutionIdentitySource
    {
        public ExecutionIdentity? Identity { get; set; }

        public int Priority => 0;

        public Option<ExecutionIdentity> TryGetIdentity() => Identity is null ? Option<ExecutionIdentity>.None : Option<ExecutionIdentity>.Some(Identity);
    }

    private sealed class NoAccessProvider : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], [], "none"));
    }
}

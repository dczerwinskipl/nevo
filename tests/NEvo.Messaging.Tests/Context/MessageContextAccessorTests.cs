using NEvo.Messaging.Context;

namespace NEvo.Messaging.Tests.Context;

public class MessageContextAccessorTests
{
    private readonly MessageContextAccessor _sut = new();

    private static MessageContext NewContext() => new(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());

    [Fact]
    public void MessageContext_ReturnsTheLastSetContext()
    {
        var context = Mock.Of<IMessageContext>();

        _sut.MessageContext = context;

        _sut.MessageContext.Should().BeSameAs(context);
    }

    [Fact]
    public async Task SettingNewContext_InChildFlow_DoesNotAffectParentFlow()
    {
        var parent = Mock.Of<IMessageContext>();
        _sut.MessageContext = parent;
        var childContext = Mock.Of<IMessageContext>();

        async Task SetInChildFlowAsync()
        {
            await Task.Yield();
            _sut.MessageContext = childContext;
            _sut.MessageContext.Should().BeSameAs(childContext);
        }

        await SetInChildFlowAsync();

        _sut.MessageContext.Should().BeSameAs(parent);
    }

    [Fact]
    public async Task SettingNewContext_DoesNotAffectAlreadyForkedFlows()
    {
        var original = Mock.Of<IMessageContext>();
        _sut.MessageContext = original;
        var contextReplaced = new TaskCompletionSource();

        async Task<IMessageContext?> ReadAfterReplacementAsync()
        {
            await contextReplaced.Task;
            return _sut.MessageContext;
        }

        var forked = ReadAfterReplacementAsync();
        _sut.MessageContext = Mock.Of<IMessageContext>();
        contextReplaced.SetResult();

        (await forked).Should().BeSameAs(original);
    }

    [Fact]
    public void BeginScope_Dispose_RestoresPreviousContext()
    {
        var parent = Mock.Of<IMessageContext>();
        _sut.MessageContext = parent;

        var scope = _sut.BeginScope(Mock.Of<IMessageContext>());
        scope.Dispose();
        scope.Dispose();

        _sut.MessageContext.Should().BeSameAs(parent);
    }

    [Fact]
    public async Task ConcurrentScopes_EachSeeOwnContext_AndParentIsIntact()
    {
        var parent = Mock.Of<IMessageContext>();
        _sut.MessageContext = parent;

        async Task<(IMessageContext expected, IMessageContext? seen)> RunAsync()
        {
            var own = Mock.Of<IMessageContext>();
            using (_sut.BeginScope(own))
            {
                await Task.Delay(10);
                await Task.Yield();
                return (own, _sut.MessageContext);
            }
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(RunAsync)));

        results.Should().OnlyContain(r => ReferenceEquals(r.expected, r.seen));
        _sut.MessageContext.Should().BeSameAs(parent);
    }

    [Fact]
    public void CreateChildContext_CopiesHeaders_AndMutationDoesNotAffectParent()
    {
        var parent = NewContext();
        parent.Headers.CorrelationId = "corr";
        parent.Headers.CausationId = "cause";
        parent.Headers["custom"] = "v";
        var childProvider = Mock.Of<IServiceProvider>();

        var child = parent.CreateChildContext(childProvider);
        child.Headers["custom"] = "changed";
        child.Headers["extra"] = "x";

        child.ServiceProvider.Should().BeSameAs(childProvider);
        child.Headers[MessageContextHeaders.CorrelationIdKey].Should().Be("corr");
        child.Headers[MessageContextHeaders.CausationIdKey].Should().Be("cause");
        parent.Headers["custom"].Should().Be("v");
        parent.Headers.Should().NotContainKey("extra");
    }

    [Fact]
    public void CreateChildContext_CopiesInheritableFeatures_AndExcludesNonInheritable()
    {
        var parent = NewContext();
        parent.SetFeature(new InheritableFeature { Value = 5 });
        parent.SetFeature(new MarkerFeature());
        parent.MarkAsIsolatedHandlerScope();

        var child = parent.CreateChildContext(Mock.Of<IServiceProvider>());

        child.GetFeature<InheritableFeature>().Value.Should().Be(5);
        ((MessageContext)child).HasFeature<MarkerFeature>().Should().BeFalse();
        child.IsIsolatedHandlerScope().Should().BeFalse();
        parent.IsIsolatedHandlerScope().Should().BeTrue();
    }

    private sealed class InheritableFeature
    {
        public int Value { get; set; }
    }

    private sealed class MarkerFeature : INonInheritableMessageContextFeature
    {
    }
}

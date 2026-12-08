using NEvo.Messaging.Context;

namespace NEvo.Messaging.Tests.Context;

public class MessageContextAccessorTests
{
    private readonly MessageContextAccessor _sut = new();

    [Fact]
    public void MessageContext_ReturnsTheLastSetContext()
    {
        var context = Mock.Of<IMessageContext>();

        _sut.MessageContext = context;

        _sut.MessageContext.Should().BeSameAs(context);
    }

    // CURRENT BEHAVIOR (AsyncLocal clearing defect, architecture.md §3).
    // The Task that introduces scoped context handling is expected to change the tests below.

    [Fact]
    public async Task SettingNewContext_InChildFlow_ClearsContextOfParentFlow()
    {
        _sut.MessageContext = Mock.Of<IMessageContext>();
        var childContext = Mock.Of<IMessageContext>();

        async Task SetInChildFlowAsync()
        {
            await Task.Yield();
            _sut.MessageContext = childContext;
            _sut.MessageContext.Should().BeSameAs(childContext);
        }

        await SetInChildFlowAsync();

        _sut.MessageContext.Should().BeNull();
    }

    [Fact]
    public async Task SettingNewContext_ClearsPreviousContext_InAlreadyForkedFlows()
    {
        _sut.MessageContext = Mock.Of<IMessageContext>();
        var contextReplaced = new TaskCompletionSource();

        async Task<IMessageContext?> ReadAfterReplacementAsync()
        {
            await contextReplaced.Task;
            return _sut.MessageContext;
        }

        var forked = ReadAfterReplacementAsync();
        _sut.MessageContext = Mock.Of<IMessageContext>();
        contextReplaced.SetResult();

        (await forked).Should().BeNull();
    }
}

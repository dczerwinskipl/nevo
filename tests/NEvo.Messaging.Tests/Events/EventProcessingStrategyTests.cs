using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Tests.Events;

public class ParallelEventProcessingStrategyTests
{
    private readonly Mock<IMessageHandlerRegistry> _registryMock = new();
    private readonly EventProcessingOptions _options = new() { DefaultExecutionMode = EventExecutionMode.Parallel };
    private readonly MessageContextAccessor _accessor = new();

    private sealed class ScopedMarker;

    private sealed class RecordingMiddleware(List<object> seen, ScopedMarker marker) : IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            lock (seen)
            {
                seen.Add(marker);
            }

            return next();
        }
    }

    private (IServiceProvider Provider, MessageContext Context) CreateContext(Dictionary<Type, Func<IServiceProvider, object>>? extra = null)
    {
        var factories = new Dictionary<Type, Func<IServiceProvider, object>> { [typeof(ScopedMarker)] = _ => new ScopedMarker() };
        foreach (var (type, factory) in extra ?? [])
        {
            factories[type] = factory;
        }
        var provider = new TestScopedServiceProvider(factories);
        var headers = new Dictionary<string, string>();
        var context = new MessageContext(headers, provider);
        context.Headers.CorrelationId = "corr-1";
        return (provider, context);
    }

    private ParallelEventProcessingStrategy Sut() => new(_registryMock.Object, _accessor, _options);

    private static Mock<IMessageHandler> Handler(Func<IMessageContext, Either<Exception, object>> body, Action<IMessageContext>? observe = null)
    {
        var handler = new Mock<IMessageHandler>();
        handler.Setup(h => h.HandleAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Returns((IMessage _, IMessageContext ctx, CancellationToken _) =>
            {
                observe?.Invoke(ctx);
                return Task.FromResult(body(ctx));
            });
        return handler;
    }

    [Fact]
    public void ShouldApply_OnlyForEvent_WhenModeIsParallel()
    {
        var (_, context) = CreateContext();

        Sut().ShouldApply(new Event(), context).Should().BeTrue();
        Sut().ShouldApply(Mock.Of<IMessage>(), context).Should().BeFalse();
        _options.DefaultExecutionMode = EventExecutionMode.Sequential;
        Sut().ShouldApply(new Event(), context).Should().BeFalse();
    }

    [Fact]
    public async Task ProcessMessageAsync_AggregatesFailures_WhenHandlersFail()
    {
        var (_, context) = CreateContext();
        var exception = new Exception();
        var evt = new Event();
        _registryMock.Setup(r => r.GetMessageHandlers(evt)).Returns([Handler(_ => Either<Exception, object>.Left(exception)).Object]);

        var result = await Sut().ProcessMessageAsync(evt, context, CancellationToken.None);

        result.ExpectLeft().Should().BeOfType<AggregateException>().Which.InnerException.Should().Be(exception);
    }

    [Fact]
    public async Task ProcessMessageAsync_GivesEachHandler_IsolatedScopeAndChildContext()
    {
        var (_, context) = CreateContext();
        var evt = new Event();
        var markers = new List<ScopedMarker>();
        var contexts = new List<IMessageContext>();
        var accessorContexts = new List<IMessageContext?>();
        void Observe(IMessageContext ctx)
        {
            lock (markers)
            {
                markers.Add(ctx.ServiceProvider.GetRequiredService<ScopedMarker>());
                contexts.Add(ctx);
                accessorContexts.Add(_accessor.MessageContext);
            }
        }
        var handlers = Enumerable.Range(0, 3).Select(_ => Handler(_ => Either<Exception, object>.Right(Unit.Default), Observe).Object).ToArray();
        _registryMock.Setup(r => r.GetMessageHandlers(evt)).Returns(handlers);
        var parentMarker = context.ServiceProvider.GetRequiredService<ScopedMarker>();
        _accessor.MessageContext = context;

        (await Sut().ProcessMessageAsync(evt, context, CancellationToken.None)).ExpectRight();

        markers.Distinct().Should().HaveCount(3).And.NotContain(parentMarker);
        contexts.Distinct().Should().HaveCount(3).And.NotContain(context);
        contexts.Select(c => c.Headers).Distinct().Should().HaveCount(3);
        contexts.Should().OnlyContain(c => c.Headers.CorrelationId == context.Headers.CorrelationId);
        accessorContexts.Should().BeEquivalentTo(contexts, o => o.WithoutStrictOrdering().Using<IMessageContext>(c => c.Subject.Should().BeSameAs(c.Expectation)).WhenTypeIs<IMessageContext>());
        _accessor.MessageContext.Should().BeSameAs(context);
        context.ServiceProvider.GetRequiredService<ScopedMarker>().Should().BeSameAs(parentMarker);
    }

    [Fact]
    public async Task ProcessMessageAsync_ResolvesHandlerMiddleware_FromTheHandlerScope()
    {
        var seen = new List<object>();
        var (_, context) = CreateContext(new()
        {
            [typeof(IEnumerable<MessageProcessingHandlerMiddlewareConfig>)] = sp =>
                new[] { new MessageProcessingHandlerMiddlewareConfig(new RecordingMiddleware(seen, sp.GetRequiredService<ScopedMarker>())) },
        });
        var evt = new Event();
        _registryMock.Setup(r => r.GetMessageHandlers(evt)).Returns(
            [Handler(_ => Either<Exception, object>.Right(Unit.Default)).Object, Handler(_ => Either<Exception, object>.Right(Unit.Default)).Object]);

        (await Sut().ProcessMessageAsync(evt, context, CancellationToken.None)).ExpectRight();

        seen.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        seen.Should().NotContain(context.ServiceProvider.GetRequiredService<ScopedMarker>());
    }
}

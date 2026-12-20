using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling.Middleware;
using System.Diagnostics.CodeAnalysis;

namespace NEvo.Messaging.Handling;

[ExcludeFromCodeCoverage]
public class MessageProcessingMiddlewareConfig(IMessageProcessingMiddleware middleware, Func<(IMessage Message, IMessageContext Context), bool>? shouldApply = null, int order = MessageProcessingStage.Custom) : MiddlewareConfig<(IMessage Message, IMessageContext Context), Either<Exception, object>>(middleware, shouldApply, order)
{
}

using NEvo.Messaging.Context;
using NEvo.Transactions.Engine;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Tests.Transactions;

/// <summary>Makes a transaction ambient for a message context's DI scope, as the engine does when it opens or joins one.</summary>
internal static class AmbientTransactionTestSupport
{
    public static IDisposable Enter(IMessageContext context, out ExecutionScope scope)
    {
        scope = new ExecutionScope(ExecutionScopeKind.Operation, "test", TransactionEngine.Current, isolated: false, 0, context.ServiceProvider);
        return TransactionEngine.Enter(scope);
    }

    public static IDisposable Attach(IMessageContext context, ITransactionBoundary boundary)
    {
        var entered = Enter(context, out var scope);
        Attach(scope, context, boundary);
        return entered;
    }

    public static void Attach(ExecutionScope scope, IMessageContext context, ITransactionBoundary boundary)
        => scope.AttachJoined(new TransactionHolder(boundary, context.ServiceProvider, TransactionEngine.TokenOf(context.ServiceProvider)));
}

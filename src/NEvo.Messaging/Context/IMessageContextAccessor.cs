namespace NEvo.Messaging.Context;

public interface IMessageContextAccessor
{
    IMessageContext? MessageContext { get; set; }

    /// <summary>
    /// Makes <paramref name="context"/> current for the calling flow without mutating holders seen by
    /// parent, sibling or already forked flows. Disposing the scope restores the previous context.
    /// </summary>
    IDisposable BeginScope(IMessageContext context);
}

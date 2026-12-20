namespace NEvo.Messaging.Context;

/// <summary>
/// Internal marker: the context belongs to an isolated handler scope (e.g. parallel strategy).
/// Never inherited by child contexts.
/// </summary>
internal sealed class IsolatedHandlerScopeFeature : INonInheritableMessageContextFeature
{
}

internal static class IsolatedHandlerScopeExtensions
{
    public static void MarkAsIsolatedHandlerScope(this IMessageContext context)
        => context.SetFeature(new IsolatedHandlerScopeFeature());

    public static bool IsIsolatedHandlerScope(this IMessageContext context)
        => context is MessageContext mc && mc.HasFeature<IsolatedHandlerScopeFeature>();
}

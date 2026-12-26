namespace NEvo.Messaging.Authorization;

public sealed class MessageAuthorizationOptions
{
    /// <summary>
    /// Registers <see cref="ScopedAccessGuardMiddleware"/>: a development and test guard that fails a handler invocation which
    /// required a scoped permission but neither checked it against the message nor consulted it.
    /// </summary>
    public bool EnableScopedAccessGuard { get; set; }
}

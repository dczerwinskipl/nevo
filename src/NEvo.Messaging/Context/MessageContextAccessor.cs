namespace NEvo.Messaging.Context;

public class MessageContextAccessor : IMessageContextAccessor
{
    private static readonly AsyncLocal<MessageContextHolder?> _current = new();

    /// <inheritdoc/>
    public IMessageContext? MessageContext
    {
        get => _current.Value?.Context;
        set
        {
            // Never mutate an existing holder: it may be shared with parent, sibling or already forked flows.
            _current.Value = value is null ? null : new MessageContextHolder(value);
        }
    }

    /// <inheritdoc/>
    public IDisposable BeginScope(IMessageContext context)
    {
        NEvo.Core.Check.Null(context);

        var previous = _current.Value;
        _current.Value = new MessageContextHolder(context);
        return new Scope(previous);
    }

    private sealed class MessageContextHolder(IMessageContext context)
    {
        public IMessageContext Context { get; } = context;
    }

    private sealed class Scope(MessageContextHolder? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _current.Value = previous;
            }
        }
    }
}

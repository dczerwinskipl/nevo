namespace NEvo.Messaging;

/// <summary>How the inbox treats events executed in <see cref="Events.EventExecutionMode.Parallel"/> mode.</summary>
public enum ParallelEventInboxMode
{
    /// <summary>Skips the message-level inbox and always runs the handler-level inbox for each parallel handler.</summary>
    HandlerLevelOnly = 0,

    /// <summary>No inbox is applied to parallel events.</summary>
    Disabled = 1,
}

/// <summary>Configures <see cref="Handling.Middleware.InboxMessageProcessingMiddleware"/>.</summary>
public sealed class InboxOptions
{
    /// <summary>Enables message-level idempotency for single-handler commands and sequential events.</summary>
    public bool EnableMessageLevel { get; set; } = true;

    /// <summary>
    /// Enables handler-level idempotency for non-parallel messages. Off by default to avoid duplicate inbox writes
    /// for single-handler commands. Parallel events are governed by <see cref="ParallelEventMode"/>.
    /// </summary>
    public bool EnableHandlerLevel { get; set; }

    /// <summary>Requires the inbox to run inside the transaction middleware when transactional messaging is registered.</summary>
    public bool RequireTransaction { get; set; } = true;

    /// <summary>Inbox behavior for parallel events.</summary>
    public ParallelEventInboxMode ParallelEventMode { get; set; } = ParallelEventInboxMode.HandlerLevelOnly;
}

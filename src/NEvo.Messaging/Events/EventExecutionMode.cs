namespace NEvo.Messaging.Events;

/// <summary>How the handlers of a single event are executed.</summary>
public enum EventExecutionMode
{
    /// <summary>Handlers run one after another in the caller's scope.</summary>
    Sequential = 0,

    /// <summary>Every handler runs concurrently in its own isolated DI scope with its own child message context.</summary>
    Parallel = 1,
}

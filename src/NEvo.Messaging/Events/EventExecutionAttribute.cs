namespace NEvo.Messaging.Events;

/// <summary>Declares the execution mode for the handlers of the annotated event type.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class EventExecutionAttribute(EventExecutionMode mode) : Attribute
{
    public EventExecutionMode Mode { get; } = mode;
}

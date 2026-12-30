using System.Collections.Concurrent;
using NEvo.Core;
using System.Reflection;

namespace NEvo.Messaging.Events;

/// <summary>Configures event handler execution. Resolution order: <see cref="ForEvent{TEvent}"/>, <see cref="EventExecutionAttribute"/>, <see cref="DefaultExecutionMode"/>.</summary>
public sealed class EventProcessingOptions
{
    private readonly ConcurrentDictionary<Type, EventExecutionMode> _overrides = new();

    /// <summary>Mode used when neither an override nor an attribute applies. Defaults to <see cref="EventExecutionMode.Sequential"/>.</summary>
    public EventExecutionMode DefaultExecutionMode { get; set; } = EventExecutionMode.Sequential;

    /// <summary>When true, sequential execution stops after the first failing handler (non-transactional processing).</summary>
    public bool StopOnFirstFailureWhenNonTransactional { get; set; }

    public EventProcessingOptions ForEvent<TEvent>(EventExecutionMode mode) where TEvent : Event
    {
        _overrides[typeof(TEvent)] = mode;
        return this;
    }

    public EventExecutionMode ResolveMode(Event @event)
        => Check.Null(@event) is IInProcessMessage ? EventExecutionMode.Sequential : ResolveMode(@event.GetType());

    private EventExecutionMode ResolveMode(Type eventType)
    {
        if (_overrides.TryGetValue(eventType, out var configured))
        {
            return configured;
        }

        var attribute = eventType.GetCustomAttribute<EventExecutionAttribute>(false);
        return attribute?.Mode ?? DefaultExecutionMode;
    }
}

namespace NEvo.Messaging.Cqrs.Queries;

/// <summary>Query types that another host answers. Mirrors <c>CommandDispatchStrategyConfiguration</c>.</summary>
public record QueryDispatchStrategyConfiguration
{
    public System.Collections.Generic.HashSet<Type> ExternalTypes { get; } = [];
}

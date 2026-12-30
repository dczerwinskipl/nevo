namespace NEvo.Ddd.EntityFramework;

/// <summary>One context that <c>AddDomainEventCheck</c> was called for.</summary>
internal sealed record DomainEventCheckRegistration(Type ContextType);

internal sealed class DomainEventCheckMarker : IDomainEventCheckMarker;

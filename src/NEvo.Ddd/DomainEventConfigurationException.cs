namespace NEvo.Ddd;

/// <summary>The host is set up in a way that would lose, leak or detach a domain event.</summary>
public sealed class DomainEventConfigurationException(string message) : InvalidOperationException(message);

using NEvo.Ddd;

namespace NEvo.Messaging.Ddd;

/// <summary>Registered by <c>AddCustomDomainEventCheck</c>: the application brings its own check.</summary>
internal sealed class CustomDomainEventCheckMarker : IDomainEventCheckMarker;

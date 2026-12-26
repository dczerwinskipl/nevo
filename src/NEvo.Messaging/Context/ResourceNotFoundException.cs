namespace NEvo.Messaging.Context;

/// <summary>
/// Intentional "not found" result of a handler. NEvo.Messaging.Web maps exactly this type (and
/// subclasses) to 404. Nothing else (e.g. <see cref="KeyNotFoundException"/>) maps to 404.
/// </summary>
public class ResourceNotFoundException(string message) : Exception(message);

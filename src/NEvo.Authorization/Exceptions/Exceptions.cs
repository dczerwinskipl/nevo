namespace NEvo.Authorization;

/// <summary>A permission is missing. The message never contains resource data.</summary>
public class PermissionDeniedException(PermissionId permission)
    : UnauthorizedAccessException($"Permission '{permission}' is required.")
{
    public PermissionId Permission { get; } = permission;
}

public sealed class IdentityUnavailableException(string message) : UnauthorizedAccessException(message);

public sealed class AccessResolutionException(AccessResolutionFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public AccessResolutionFailure Failure { get; } = failure;
}

public enum AccessResolutionFailure
{
    ProviderUnavailable,
    SubjectResolutionNotSupported,
    InvalidProviderResponse
}

public sealed class AuthorizationConfigurationException(string message) : InvalidOperationException(message);

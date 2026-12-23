using NEvo.Authorization.Extensibility;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NEvo.Authorization;

/// <summary>Resolution pipeline: subject check, provider call, normalization, diagnostics, registry filtering.</summary>
internal sealed class AccessSnapshotResolver(
    IAccessProvider provider,
    IPermissionRegistry registry,
    TimeProvider timeProvider,
    ILogger<AccessSnapshotResolver>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<AccessSnapshotResolver>.Instance;

    public async Task<Either<Exception, AccessSnapshot>> ResolveAsync(ExecutionIdentity identity, CancellationToken cancellationToken)
    {
        var isDelegated = identity.Subject.Match(subject => subject != identity.Actor, () => false);
        if (isDelegated && !provider.Capabilities.HasFlag(AccessProviderCapabilities.SubjectResolution))
            return new AccessResolutionException(
                AccessResolutionFailure.SubjectResolutionNotSupported,
                "The access provider cannot resolve access for a subject other than the actor.");

        Either<Exception, AccessSource> response;
        try
        {
            response = await provider.ResolveAsync(new AccessRequest(identity), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            return new AccessResolutionException(AccessResolutionFailure.ProviderUnavailable, "The access provider failed.", ex);
        }

        Exception? failure = null;
        AccessSource? source = null;
        response.Match(Right: s => source = s, Left: e => failure = e);

        if (failure is OperationCanceledException)
            return failure;
        if (failure is AccessResolutionException)
            return failure;
        if (failure is not null)
            return new AccessResolutionException(AccessResolutionFailure.ProviderUnavailable, "The access provider failed.", failure);
        if (source is null)
            return new AccessResolutionException(AccessResolutionFailure.InvalidProviderResponse, "The access provider returned no access source.");

        NormalizationResult normalized;
        try
        {
            normalized = GrantNormalizer.Normalize(source, registry);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AccessResolutionException(AccessResolutionFailure.InvalidProviderResponse, "The access source could not be normalized.", ex);
        }

        foreach (var diagnostic in normalized.Diagnostics)
            _logger.LogWarning("Authorization grant diagnostic {Kind}: {Message}", diagnostic.Kind, diagnostic.Message);

        var grants = normalized.Grants.Where(g => registry.Find(g.Permission).IsSome).ToList();
        return new AccessSnapshot(identity, grants, timeProvider.GetUtcNow(), source.Revision);
    }
}

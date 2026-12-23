using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Iam.Guards;
using OpenIddict.Abstractions;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>
/// Removes expired and unusable tokens and authorizations inside an <see cref="IamProtocolScope"/>. It replaces OpenIddict's
/// Quartz integration, which would run outside the scope and be rejected.
/// </summary>
internal sealed class IamTokenPruningService(
    IServiceScopeFactory scopes,
    IOptions<IamIdentityOptions> options,
    TimeProvider time,
    ILogger<IamTokenPruningService> logger) : BackgroundService
{
    public async Task<(long Tokens, long Authorizations)> PruneAsync(CancellationToken cancellationToken)
    {
        var threshold = time.GetUtcNow() - options.Value.PruningMinimumAge;
        await using var scope = scopes.CreateAsyncScope();
        using (IamProtocolScope.Begin())
        {
            // Tokens first: an authorization is pruned only when it has none left.
            var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken);
            var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>()
                .PruneAsync(threshold, cancellationToken);
            return (tokens, authorizations);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PruningInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var (tokens, authorizations) = await PruneAsync(stoppingToken);
                    logger.LogDebug("Pruned {Tokens} tokens and {Authorizations} authorizations.", tokens, authorizations);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Token pruning failed; it runs again at the next interval.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }
}

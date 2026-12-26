using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OpenIddict.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Abstractions.OpenIddictExceptions;

namespace NEvo.Iam.Identity.Persistence;

// Revocation, pruning and deletion run as tracked changes saved with SaveChanges, never as bulk DML (owner decision 90bf2fef).
// SaveChanges is admitted by what is pending (an audited operation, or protocol state under the protocol scope), so it needs no
// query tag and no command permit, on any provider. The stores pin the OpenIddict option, so a host cannot switch bulk DML back on.
// The revocation methods are overridden because OpenIddict's tracked path saves once per row, which costs quadratic time.

internal sealed class IamOpenIddictApplicationStore(
    IMemoryCache cache,
    IOpenIddictEntityFrameworkCoreContext context,
    IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreApplicationStore(cache, context, new TrackedOperationsOptions(options));

internal sealed class IamOpenIddictAuthorizationStore(
    IMemoryCache cache,
    IOpenIddictEntityFrameworkCoreContext context,
    IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreAuthorizationStore(cache, context, new TrackedOperationsOptions(options))
{
    public override ValueTask<long> RevokeAsync(string? subject, string? client, string? status, string? type, CancellationToken cancellationToken)
        => Revoke(set =>
        {
            if (!string.IsNullOrEmpty(subject))
                set = set.Where(a => a.Subject == subject);
            if (!string.IsNullOrEmpty(client))
                set = set.Where(a => a.Application!.Id == client);
            if (!string.IsNullOrEmpty(status))
                set = set.Where(a => a.Status == status);
            if (!string.IsNullOrEmpty(type))
                set = set.Where(a => a.Type == type);
            return set;
        }, cancellationToken);

    public override ValueTask<long> RevokeByApplicationIdAsync(string identifier, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        return Revoke(set => set.Where(a => a.Application!.Id == identifier), cancellationToken);
    }

    public override ValueTask<long> RevokeBySubjectAsync(string subject, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        return Revoke(set => set.Where(a => a.Subject == subject), cancellationToken);
    }

    private async ValueTask<long> Revoke(
        Func<IQueryable<OpenIddictEntityFrameworkCoreAuthorization>, IQueryable<OpenIddictEntityFrameworkCoreAuthorization>> filter,
        CancellationToken cancellationToken)
    {
        var db = await Context.GetDbContextAsync(cancellationToken);
        var rows = await filter(db.Set<OpenIddictEntityFrameworkCoreAuthorization>().AsTracking())
            .Where(a => a.Status != Statuses.Revoked)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.Status = Statuses.Revoked;
            row.ConcurrencyToken = Guid.NewGuid().ToString();
        }

        return await TrackedRevocation.SaveAsync(db, rows.Count, cancellationToken);
    }
}

internal sealed class IamOpenIddictTokenStore(
    IMemoryCache cache,
    IOpenIddictEntityFrameworkCoreContext context,
    IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreTokenStore(cache, context, new TrackedOperationsOptions(options))
{
    public override ValueTask<long> RevokeAsync(string? subject, string? client, string? status, string? type, CancellationToken cancellationToken)
        => Revoke(set =>
        {
            if (!string.IsNullOrEmpty(subject))
                set = set.Where(t => t.Subject == subject);
            if (!string.IsNullOrEmpty(client))
                set = set.Where(t => t.Application!.Id == client);
            if (!string.IsNullOrEmpty(status))
                set = set.Where(t => t.Status == status);
            if (!string.IsNullOrEmpty(type))
                set = set.Where(t => t.Type == type);
            return set;
        }, cancellationToken);

    public override ValueTask<long> RevokeByApplicationIdAsync(string identifier, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        return Revoke(set => set.Where(t => t.Application!.Id == identifier), cancellationToken);
    }

    public override ValueTask<long> RevokeByAuthorizationIdAsync(string identifier, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        return Revoke(set => set.Where(t => t.Authorization!.Id == identifier), cancellationToken);
    }

    public override ValueTask<long> RevokeBySubjectAsync(string subject, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        return Revoke(set => set.Where(t => t.Subject == subject), cancellationToken);
    }

    private async ValueTask<long> Revoke(
        Func<IQueryable<OpenIddictEntityFrameworkCoreToken>, IQueryable<OpenIddictEntityFrameworkCoreToken>> filter,
        CancellationToken cancellationToken)
    {
        var db = await Context.GetDbContextAsync(cancellationToken);
        var rows = await filter(db.Set<OpenIddictEntityFrameworkCoreToken>().AsTracking())
            .Where(t => t.Status != Statuses.Revoked)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.Status = Statuses.Revoked;
            row.ConcurrencyToken = Guid.NewGuid().ToString();
        }

        return await TrackedRevocation.SaveAsync(db, rows.Count, cancellationToken);
    }
}

internal static class TrackedRevocation
{
    /// <summary>
    /// Saves the revoked rows together. As in OpenIddict's contract, a row changed concurrently is left as it is, the others are
    /// still revoked, and the call then fails. Inside an audited operation that failure rolls everything back.
    /// </summary>
    public static async ValueTask<long> SaveAsync(DbContext db, int count, CancellationToken cancellationToken)
    {
        List<Exception> conflicts = [];
        var skipped = 0;
        while (true)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateConcurrencyException exception) when (exception.Entries.Count > 0)
            {
                // Every round removes at least one row, so the loop ends.
                skipped += exception.Entries.Count;
                foreach (var entry in exception.Entries)
                    entry.State = EntityState.Detached;
                conflicts.Add(exception);
            }
        }

        if (conflicts.Count > 0)
            throw new AggregateException(
                $"{skipped} of {count} entries were changed concurrently and were not revoked.",
                conflicts.Select(e => new ConcurrencyException("The entry was changed concurrently.", e)));

        return count;
    }
}

/// <summary>The host's options with bulk operations always disabled.</summary>
internal sealed class TrackedOperationsOptions(IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> inner)
    : IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions>
{
    public OpenIddictEntityFrameworkCoreOptions CurrentValue => Tracked(inner.CurrentValue);

    public OpenIddictEntityFrameworkCoreOptions Get(string? name) => Tracked(inner.Get(name));

    public IDisposable? OnChange(Action<OpenIddictEntityFrameworkCoreOptions, string?> listener) => inner.OnChange(listener);

    // The instance itself is returned: it carries what OpenIddict post-configures, for example the TimeProvider.
    private static OpenIddictEntityFrameworkCoreOptions Tracked(OpenIddictEntityFrameworkCoreOptions options)
    {
        options.DisableBulkOperations = true;
        return options;
    }
}

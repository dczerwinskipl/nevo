using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Iam.Features;
using NEvo.Transactions;

namespace NEvo.Iam.Management;

/// <summary>
/// The host-approved upgrade of the system role (architecture §7e, DEC-26): it changes the definition of <c>iam-administrator</c>,
/// so every current holder gets its IAM management permissions, when <c>Iam:SystemRoleUpgrade</c> names the version of this host's
/// own definition and the proposal for it is pending or dismissed. It creates, changes or restores no assignment, grants no
/// business permission and handles no application template. Registered after <see cref="IamCatalogSync"/> and before
/// <see cref="IamBootstrap"/>.
/// </summary>
internal sealed class IamSystemRoleUpgrade(
    IServiceProvider services,
    IamDefinitions definitions,
    IOptions<IamOptions> options,
    TimeProvider clock,
    ILogger<IamSystemRoleUpgrade> logger) : IHostedService
{
    internal const string Operation = "iam.system-role.upgrade";
    internal const string UpgradedAction = "iam.system-role.upgraded";
    internal const string SettingName = $"{IamOptions.SectionName}:{nameof(IamOptions.SystemRoleUpgrade)}";

    /// <summary>The attempts in total (architecture §7e); not an option.</summary>
    internal const int MaxAttempts = 5;

    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);
    private static readonly ExecutionIdentity Identity = ExecutionIdentity.System("iam-system-role-upgrade");

    /// <summary>
    /// Without a matching approval nothing is written and the start never fails because of the setting. With one, a conflict with a
    /// concurrent change repeats the complete upgrade in a new scope; any other failure fails the host start.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var template = definitions.AdministratorTemplate();
        var approved = options.Value.SystemRoleUpgrade;
        if (!string.Equals(approved, template.Hash, StringComparison.Ordinal))
        {
            await ReportAsync(template, approved, cancellationToken);
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            var result = await ExecuteAsync(template, cancellationToken);
            if (result.IsRight)
            {
                result.IfRight(upgraded =>
                {
                    if (upgraded)
                        logger.LogInformation("IAM system role '{Role}' was upgraded to the approved version {Version}.", template.TemplateId, template.Hash);
                });
                return;
            }

            var error = result.LeftToSeq().Single();
            if (error is not IamConcurrencyConflictException || attempt >= MaxAttempts)
                throw new InvalidOperationException($"IAM operation '{Operation}' failed at startup; the host does not start.", error);

            logger.LogInformation(
                "IAM operation {Operation} lost attempt {Attempt} of {MaxAttempts} to a concurrent change; repeating it.",
                Operation, attempt, MaxAttempts);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // No approval of this version: a pending upgrade is a Warning on every start; a value that matches nothing is only noted.
    private async Task ReportAsync(RoleTemplate template, string? approved, CancellationToken cancellationToken)
    {
        var version = template.Hash;
        await using var read = await services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync(cancellationToken);
        var pending = await read.Set<RoleTemplateProposal>().AsNoTracking()
                .AnyAsync(p => p.TemplateId == template.TemplateId && p.TemplateHash == version && p.Status == ProposalStatus.Pending, cancellationToken)
            && await read.Set<RoleEntity>().AsNoTracking()
                .AnyAsync(r => r.RoleId == template.TemplateId && r.TemplateId == template.TemplateId && r.IsSystem && r.TemplateHash != version, cancellationToken);
        if (!pending)
        {
            if (approved is not null)
                logger.LogInformation("{Setting} is set to a value that matches no pending upgrade of '{Role}'; nothing is changed.", SettingName, template.TemplateId);
            return;
        }

        var current = await read.Set<RolePermission>().AsNoTracking()
            .Where(p => p.RoleId == template.TemplateId).Select(p => p.PermissionId).ToListAsync(cancellationToken);
        var target = template.Permissions.Select(p => p.Value).ToList();
        logger.LogWarning(
            "IAM system role '{Role}' has a pending upgrade to version {Version} (added: [{Added}]; removed: [{Removed}]). {Mismatch}To apply it for every current holder of the role, set {Setting} to that version.",
            template.TemplateId, version, AuditDetails.Ids(target.Except(current, StringComparer.Ordinal)),
            AuditDetails.Ids(current.Except(target, StringComparer.Ordinal)),
            approved is null ? string.Empty : "The configured value does not match this version, so nothing is changed. ", SettingName);
    }

    private async Task<Either<Exception, bool>> ExecuteAsync(RoleTemplate template, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        using (scope.ServiceProvider.GetService<IExecutionIdentityScope>()?.Begin(Identity))
        {
            return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>()
                .ExecuteAsync<IServiceProvider, bool>(Operation, Policy, (inner, token) => UpgradeAsync(inner, template, token), cancellationToken);
        }
    }

    // The §7d protocol: the role is read first, then what is derived from it; the revision advances before any other change.
    private async Task<Either<Exception, bool>> UpgradeAsync(IServiceProvider scoped, RoleTemplate template, CancellationToken cancellationToken)
    {
        var db = scoped.GetRequiredService<IamDbContext>();
        var audit = scoped.GetRequiredService<IAuditLog>();
        var version = template.Hash;

        // The coordinator may run this again in the same scope after a transient failure.
        db.ChangeTracker.Clear();

        var role = await RoleRevision.ReadAsync(db, template.TemplateId, cancellationToken);
        if (role is null || !role.IsSystem || role.TemplateId != template.TemplateId)
            return new InvalidOperationException($"'{template.TemplateId}' is not provisioned as the system role; the approved upgrade cannot be applied.");
        if (role.TemplateHash == version)
            return false;

        var proposal = await db.Set<RoleTemplateProposal>()
            .FirstOrDefaultAsync(p => p.TemplateId == template.TemplateId && p.TemplateHash == version, cancellationToken);
        if (proposal is null || proposal.Status == ProposalStatus.Applied)
            return false;

        var rows = await db.Set<RolePermission>().Where(p => p.RoleId == role.RoleId).ToListAsync(cancellationToken);
        var currentIds = rows.Select(p => p.PermissionId).ToHashSet(StringComparer.Ordinal);
        // From this host's verified definition only, never from the JSON stored in the proposal.
        var targetIds = template.Permissions.Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var added = targetIds.Where(id => !currentIds.Contains(id)).ToArray();
        var removed = rows.Where(r => !targetIds.Contains(r.PermissionId)).ToArray();

        if ((await RoleRevision.AdvanceAsync(db, role, cancellationToken)).Failed(out var conflict, out _))
            return conflict;

        var now = clock.GetUtcNow();
        var previousVersion = role.TemplateHash ?? string.Empty;
        var previousStatus = proposal.Status;
        db.RemoveRange(removed);
        foreach (var id in added)
            db.Add(new RolePermission { RoleId = role.RoleId, PermissionId = id });
        role.DisplayName = template.DisplayName;
        role.TemplateHash = version;
        role.UpdatedAt = now;
        proposal.Status = ProposalStatus.Applied;
        proposal.ResolvedAt = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            return new IamConcurrencyConflictException(role.RoleId, exception);
        }

        // Saved after the state rows, so a failure of the audit store is never taken for a conflict.
        audit.Record(new AuditEvent(UpgradedAction, role.RoleId, AuditDetails.Of(
            ("proposal", proposal.Id.ToString("D")), ("version", version), ("previousVersion", previousVersion),
            ("previousStatus", previousStatus.ToString()), ("approval", SettingName), ("approvedVersion", version),
            ("added", AuditDetails.Ids(added)), ("removed", AuditDetails.Ids(removed.Select(r => r.PermissionId)))))
        {
            Actor = Identity.Actor
        });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

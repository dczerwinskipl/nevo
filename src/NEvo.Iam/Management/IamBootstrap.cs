using System.Data.Common;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Features;
using NEvo.Transactions;

namespace NEvo.Iam.Management;

internal enum BootstrapOutcome
{
    NotConfigured,
    AlreadyCompleted,
    Completed,
    LostRace
}

/// <summary>
/// The bootstrap run (architecture §7 "Bootstrap", DEC-17): host-controlled trust establishment, not a management operation and not
/// a bypass. Registered after <see cref="IamCatalogSync"/>, so it starts once the catalog is synchronized and <c>iam-administrator</c>
/// is provisioned. For a configured subject and an unconsumed nonce it validates the whole configuration before any write, then
/// runs one audited operation (<see cref="IAuditedExecutor"/>, store <c>nevo-iam</c>) whose single transaction claims the nonce
/// (<c>BootstrapRuns</c>), assigns <c>iam-administrator</c> and writes one direct grant per configured business permission
/// (<c>Unrestricted</c> on each declared dimension, provenance <c>bootstrap:&lt;nonce&gt;</c>), each with its success record.
/// It never creates users or passwords and never grants anything else.
/// </summary>
internal sealed class IamBootstrap(
    IServiceProvider services,
    IamDefinitions definitions,
    IOptions<IamOptions> options,
    TimeProvider clock,
    ILogger<IamBootstrap> logger) : IHostedService
{
    internal const string Operation = "iam.bootstrap";
    internal const int MaxNonceLength = 200;
    internal const string RoleAssignedAction = "iam.bootstrap.role-assigned";
    internal const string PermissionGrantedAction = "iam.bootstrap.permission-granted";

    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);
    private static readonly ExecutionIdentity Identity = ExecutionIdentity.System("iam-bootstrap");

    /// <summary>A failed run, including an invalid configuration, fails the host start.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(cancellationToken);
        result.IfLeft(error =>
        {
            if (error is IamBootstrapValidationException)
                ExceptionDispatchInfo.Capture(error).Throw();
            throw new InvalidOperationException($"IAM operation '{Operation}' failed at startup; the host does not start.", error);
        });
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<Either<Exception, BootstrapOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.BootstrapAdministratorSubject))
            return BootstrapOutcome.NotConfigured;

        // A consumed nonce does nothing, even when the list changed; a revoked assignment or grant is never restored.
        if (IsValidNonce(settings.BootstrapNonce) && await IsConsumedAsync(settings.BootstrapNonce, cancellationToken))
        {
            await WarnIfNotRestoredAsync(settings, cancellationToken);
            return BootstrapOutcome.AlreadyCompleted;
        }

        await using var scope = services.CreateAsyncScope();
        Either<Exception, BootstrapOutcome> result;
        using (scope.ServiceProvider.GetService<IExecutionIdentityScope>()?.Begin(Identity))
        {
            result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>()
                .ExecuteAsync<IServiceProvider, BootstrapOutcome>(Operation, Policy, (inner, token) => RunOnceAsync(inner, settings, token), cancellationToken);
        }

        result.IfRight(outcome =>
        {
            if (outcome == BootstrapOutcome.LostRace)
                logger.LogInformation("IAM bootstrap nonce {Nonce} was consumed by a concurrent host; bootstrap is complete.", settings.BootstrapNonce);
            else
                logger.LogInformation("IAM bootstrap run {Nonce} completed for {Subject}.", settings.BootstrapNonce, settings.BootstrapAdministratorSubject);
        });
        return result;
    }

    private async Task<Either<Exception, BootstrapOutcome>> RunOnceAsync(IServiceProvider scoped, IamOptions settings, CancellationToken cancellationToken)
    {
        var nonce = settings.BootstrapNonce;
        var registry = services.GetRequiredService<IPermissionRegistry>();

        // Validation reads through a read-only instance: the operation's own transaction starts with the claim, so a concurrent
        // host that lost the race fails on the nonce key, not on a lock it holds.
        bool recovery;
        var granted = new List<PermissionDescriptor>();
        var invalid = new Dictionary<string, string>(StringComparer.Ordinal);
        Principal? subject = null;
        await using (var read = await services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync(cancellationToken))
        {
            if (!await read.Set<RoleEntity>().AsNoTracking().AnyAsync(r => r.RoleId == IamDefinitions.AdministratorTemplateId && r.IsSystem, cancellationToken))
                return new InvalidOperationException($"The system role '{IamDefinitions.AdministratorTemplateId}' is not provisioned; the IAM bootstrap cannot run.");

            subject = ParseSubject(settings.BootstrapAdministratorSubject);
            if (subject is null)
                invalid["subject"] = "malformed";
            if (!IsValidNonce(nonce))
                invalid["nonce"] = "malformed";

            var catalog = (await read.Set<CatalogPermission>().AsNoTracking().Where(p => p.Source == settings.ApplicationSource).ToListAsync(cancellationToken))
                .ToDictionary(p => p.PermissionId, StringComparer.Ordinal);
            var malformed = new List<int>();
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            var missing = new SortedSet<string>(StringComparer.Ordinal);
            var management = new SortedSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < settings.BootstrapGrants.Count; index++)
            {
                var raw = settings.BootstrapGrants[index];
                if (raw is null || !ScopeJson.TryParsePermission(raw, out var id))
                    malformed.Add(index);
                else if (definitions.IsManagementPermission(id))
                    management.Add(raw);
                else if (catalog.TryGetValue(raw, out var row) && row.Status == CatalogStatus.Missing)
                    missing.Add(raw);
                else if (row is null || registry.Find(id).IfNoneUnsafe((PermissionDescriptor?)null) is not { } descriptor)
                    unknown.Add(raw);
                else if (granted.All(g => g.Id != id))
                    granted.Add(descriptor);
            }

            // Malformed entries are reported by position only: their raw values never reach the audit record.
            if (malformed.Count > 0)
                invalid["malformed"] = string.Join(",", malformed);
            if (unknown.Count > 0)
                invalid["unknown"] = string.Join(",", unknown);
            if (missing.Count > 0)
                invalid["missing"] = string.Join(",", missing);
            if (management.Count > 0)
                invalid["management"] = string.Join(",", management);
            if (invalid.Count > 0)
                return new IamBootstrapValidationException(invalid);

            recovery = await read.Set<BootstrapRunEntity>().AsNoTracking().AnyAsync(cancellationToken);
        }

        var db = scoped.GetRequiredService<IamDbContext>();
        var audit = scoped.GetRequiredService<IAuditLog>();
        var operationId = audit.Current.MatchUnsafe(c => (Guid?)c.OperationId, () => null);
        var now = clock.GetUtcNow();
        var kind = SubjectKinds.Of(subject!.Kind);

        // The claim: the nonce is the run's identity. The loser of a race fails here, before it wrote anything else.
        db.Add(new BootstrapRunEntity { Nonce = nonce, SubjectKind = kind, SubjectId = subject.Id, CompletedAt = now, AuditEntryId = operationId });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException or DbException)
        {
            db.ChangeTracker.Clear();
            if (await IsConsumedAsync(nonce, cancellationToken))
                return BootstrapOutcome.LostRace;
            return exception;
        }

        // The assignment changes who holds the role, so it takes part in the role's concurrency boundary (§7d). After the claim:
        // a host that lost the race never gets here. A conflict rolls the claim back and fails this start.
        if (await RoleRevision.ReadAsync(db, IamDefinitions.AdministratorTemplateId, cancellationToken) is not { } administrator)
            return new InvalidOperationException($"The system role '{IamDefinitions.AdministratorTemplateId}' is not provisioned; the IAM bootstrap cannot run.");
        if ((await RoleRevision.AdvanceAsync(db, administrator, cancellationToken)).Failed(out var conflict, out _))
            return conflict;

        var run = recovery ? "recovery" : "initial";
        var provenance = $"bootstrap:{nonce}";
        var assignmentId = Guid.NewGuid();
        db.Add(new RoleAssignmentEntity
        {
            AssignmentId = assignmentId,
            SubjectKind = kind,
            SubjectId = subject.Id,
            RoleId = IamDefinitions.AdministratorTemplateId,
            Provenance = provenance,
            CreatedAt = now
        });
        audit.Record(Event(RoleAssignedAction, subject, ("nonce", nonce), ("run", run),
            ("role", IamDefinitions.AdministratorTemplateId), ("assignment", assignmentId.ToString("D"))));

        foreach (var permission in granted)
        {
            var grantId = Guid.NewGuid();
            var constraints = ScopeJson.Serialize(permission.Dimensions.ToDictionary(
                d => d.Id, ScopeConstraint (_) => new ScopeConstraint.Unrestricted(), StringComparer.Ordinal));
            db.Add(new DirectGrantEntity
            {
                GrantId = grantId,
                SubjectKind = kind,
                SubjectId = subject.Id,
                PermissionId = permission.Id.Value,
                Constraints = constraints,
                Provenance = provenance,
                CreatedAt = now
            });
            audit.Record(Event(PermissionGrantedAction, subject, ("nonce", nonce), ("run", run),
                ("permission", permission.Id.Value), ("grant", grantId.ToString("D")), ("scope", constraints)));
        }

        await db.SaveChangesAsync(cancellationToken);
        return BootstrapOutcome.Completed;
    }

    private async Task<bool> IsConsumedAsync(string nonce, CancellationToken cancellationToken)
    {
        await using var read = await services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync(cancellationToken);
        return await read.Set<BootstrapRunEntity>().AsNoTracking().AnyAsync(r => r.Nonce == nonce, cancellationToken);
    }

    private async Task WarnIfNotRestoredAsync(IamOptions settings, CancellationToken cancellationToken)
    {
        if (ParseSubject(settings.BootstrapAdministratorSubject) is not { } subject)
            return;

        var kind = SubjectKinds.Of(subject.Kind);
        var provenance = $"bootstrap:{settings.BootstrapNonce}";
        await using var read = await services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync(cancellationToken);
        var assigned = await read.Set<RoleAssignmentEntity>().AsNoTracking()
            .AnyAsync(a => a.SubjectKind == kind && a.SubjectId == subject.Id && a.RoleId == IamDefinitions.AdministratorTemplateId, cancellationToken);
        if (!assigned)
            logger.LogWarning(
                "IAM bootstrap nonce {Nonce} is already consumed and {Subject} no longer holds '{Role}'; it is not restored. Set a new Iam:Bootstrap:Nonce for an audited recovery run.",
                settings.BootstrapNonce, subject.ToKey(), IamDefinitions.AdministratorTemplateId);

        var held = await read.Set<DirectGrantEntity>().AsNoTracking()
            .Where(g => g.SubjectKind == kind && g.SubjectId == subject.Id && g.Provenance == provenance)
            .Select(g => g.PermissionId)
            .ToListAsync(cancellationToken);
        var notApplied = settings.BootstrapGrants.Where(g => g is not null && !held.Contains(g)).Distinct(StringComparer.Ordinal).Count();
        if (notApplied > 0)
            logger.LogWarning(
                "IAM bootstrap nonce {Nonce} is already consumed; {Count} configured grant(s) are not held from it and are not applied. Set a new Iam:Bootstrap:Nonce for an audited recovery run.",
                settings.BootstrapNonce, notApplied);
    }

    private static Principal? ParseSubject(string? value)
    {
        try
        {
            var subject = Principal.ParseKey(value!);
            return subject.Id.Length <= 400 ? subject : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsValidNonce(string? nonce) => !string.IsNullOrWhiteSpace(nonce) && nonce.Length <= MaxNonceLength;

    private static AuditEvent Event(string action, Principal subject, params (string Key, string Value)[] details)
        => new(action, subject.ToKey(), details.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal)) { Actor = Identity.Actor };
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Transactions;

namespace NEvo.Iam.Management;

/// <summary>
/// Startup synchronization (§7): the permission catalog of this host's source, then the role templates including the system role
/// <c>iam-administrator</c>. Each step is an audited operation in a coordinator transaction on <c>nevo-iam</c>, with one success
/// record per change. It never grants anything. Registered as a hosted service, it completes before any hosted service registered
/// after it (the bootstrap service) starts.
/// </summary>
internal sealed class IamCatalogSync(
    IServiceProvider services,
    IamDefinitions definitions,
    IOptions<IamOptions> options,
    TimeProvider clock,
    ILogger<IamCatalogSync> logger) : IHostedService
{
    internal const string CatalogOperation = "iam.catalog.sync";
    internal const string TemplatesOperation = "iam.role-templates.provision";

    /// <summary>The attempts of the complete synchronization in total (architecture §7e); not an option.</summary>
    internal const int MaxAttempts = 5;

    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);
    private static readonly Principal SyncActor = new(PrincipalKind.System, "iam-sync");

    public string Source => options.Value.ApplicationSource;

    /// <summary>
    /// Runs the complete synchronization, catalog then templates, at most <see cref="MaxAttempts"/> times (architecture §7e). Only a
    /// recognized conflict with a concurrent host repeats it, from the start, in new scopes, contexts and transactions; the retries of
    /// the transaction coordinator for transient failures are separate. Any other failure fails the host start at once.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        VerifyManagementPermissions();

        for (var attempt = 1; ; attempt++)
        {
            var operation = CatalogOperation;
            var result = await SyncCatalogAsync(cancellationToken);
            if (result.IsRight)
            {
                operation = TemplatesOperation;
                result = await ProvisionTemplatesAsync(cancellationToken);
            }

            if (result.IsRight)
                return;

            var error = result.LeftToSeq().Single();
            if (FindCarrier(error) is not { } carrier)
                throw StartFailed(operation, error);

            // Decided only now: the attempt has rolled back completely, so the failed transaction holds no lock on the row.
            if (!await IsConflictAsync(carrier, cancellationToken))
                throw StartFailed(operation, carrier.Cause ?? error);

            if (attempt >= MaxAttempts)
                throw StartFailed(operation, carrier.Cause ?? error);

            logger.LogInformation(
                "IAM operation {Operation} lost attempt {Attempt} of {MaxAttempts} to a concurrent host; repeating the synchronization (repeat {Repeat}).",
                operation, attempt, MaxAttempts, attempt);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Upserts the registry's descriptors by (source, permission id) and marks this source's absent permissions Missing.</summary>
    public Task<Either<Exception, Unit>> SyncCatalogAsync(CancellationToken cancellationToken)
        => ExecuteAsync(CatalogOperation, CatalogAsync, cancellationToken);

    /// <summary>Creates roles from templates once and proposes changed template definitions.</summary>
    public Task<Either<Exception, Unit>> ProvisionTemplatesAsync(CancellationToken cancellationToken)
        => ExecuteAsync(TemplatesOperation, TemplatesAsync, cancellationToken);

    private static InvalidOperationException StartFailed(string operation, Exception cause)
        => new($"IAM operation '{operation}' failed at startup; the host does not start.", cause);

    private static ISyncSaveFailure? FindCarrier(Exception error)
    {
        var pending = new Stack<Exception>();
        pending.Push(error);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current is ISyncSaveFailure carrier)
                return carrier;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                    pending.Push(inner);
            }
            else if (current.InnerException is { } next)
            {
                pending.Push(next);
            }
        }

        return null;
    }

    private async Task<bool> IsConflictAsync(ISyncSaveFailure carrier, CancellationToken cancellationToken)
    {
        if (carrier is SyncUpdateConflictException)
            return true;

        // A failed insert is a conflict only when its own row now exists, read by a new context outside any transaction.
        var insert = (SyncInsertFailedException)carrier;
        try
        {
            await using var read = await services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync(cancellationToken);
            return await insert.Exists(read, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "IAM startup could not check whether {Row} was inserted by a concurrent host.", insert.Row);
            return false;
        }
    }

    // Management permissions are classified by id, so the registry must hold the very definitions of the trusted types:
    // an application's permission with a management id must never join iam-administrator.
    private void VerifyManagementPermissions()
    {
        var registry = services.GetRequiredService<IPermissionRegistry>();
        foreach (var descriptor in definitions.ManagementDescriptors)
        {
            if (!registry.Find(descriptor.Id).Match(registered => ReferenceEquals(registered, descriptor), () => false))
                throw new AuthorizationConfigurationException(
                    $"IAM management permission '{descriptor.Id}' is not registered from its IAM definition. Register IAM with UseNevoIam(), the permissions of NEvo.Iam.Identity with AddPermissionsFrom(typeof(IamUser).Assembly), and do not define that id elsewhere.");
        }
    }

    private async Task<Either<Exception, Unit>> ExecuteAsync(
        string operation, Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> work, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>()
            .ExecuteAsync<IServiceProvider, Unit>(operation, Policy, work, cancellationToken);
    }

    // Both steps read and decide everything first, then write in this order: inserts (one row per save, in a fixed key order),
    // catalog updates (one save with only them), audit records (the last save). The kind of save that fails is what recognizes a
    // conflict after the rollback (§7e); a failed save of anything else is never one.
    private async Task<Either<Exception, Unit>> CatalogAsync(IServiceProvider scoped, CancellationToken cancellationToken)
    {
        var db = scoped.GetRequiredService<IamDbContext>();
        var audit = scoped.GetRequiredService<IAuditLog>();
        var registry = services.GetRequiredService<IPermissionRegistry>();
        var source = Source;
        var now = clock.GetUtcNow();

        var existing = (await db.Set<CatalogPermission>().Where(p => p.Source == source).ToListAsync(cancellationToken))
            .ToDictionary(p => p.PermissionId, StringComparer.Ordinal);
        var current = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var inserts = new List<CatalogPermission>();
        var updates = new List<Action>();
        var events = new List<AuditEvent>();

        foreach (var descriptor in registry.All.OrderBy(d => d.Id.Value, StringComparer.Ordinal))
        {
            var id = descriptor.Id.Value;
            var hash = IamHashing.Hash(descriptor);
            current.Add(id);

            if (!existing.TryGetValue(id, out var row))
            {
                var added = new CatalogPermission { Source = source, PermissionId = id, FirstSeenAt = now };
                Apply(added, descriptor, hash, now);
                inserts.Add(added);
                events.Add(Event("iam.catalog.permission-added", id, ("source", source), ("version", hash)));
            }
            else if (row.DescriptorHash != hash || row.Status != CatalogStatus.Active)
            {
                var restored = row.Status == CatalogStatus.Missing;
                var previous = row.DescriptorHash;
                updates.Add(() => Apply(row, descriptor, hash, now));
                events.Add(Event(
                    restored ? "iam.catalog.permission-restored" : "iam.catalog.permission-updated",
                    id, ("source", source), ("version", hash), ("previousVersion", previous)));
            }
        }

        foreach (var row in existing.Values.Where(r => !current.Contains(r.PermissionId) && r.Status == CatalogStatus.Active).OrderBy(r => r.PermissionId, StringComparer.Ordinal))
        {
            updates.Add(() =>
            {
                row.Status = CatalogStatus.Missing;
                row.UpdatedAt = now;
            });
            events.Add(Event("iam.catalog.permission-missing", row.PermissionId, ("source", source), ("version", row.DescriptorHash)));
        }

        foreach (var added in inserts)
        {
            var id = added.PermissionId;
            db.Add(added);
            await SaveInsertAsync(
                db, $"catalog permission '{source}/{id}'",
                (read, token) => read.Set<CatalogPermission>().AsNoTracking().AnyAsync(p => p.Source == source && p.PermissionId == id, token),
                cancellationToken);
        }

        if (updates.Count > 0)
        {
            foreach (var update in updates)
                update();
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                throw new SyncUpdateConflictException(exception);
            }
        }

        await SaveRecordsAsync(db, audit, events, cancellationToken);
        return Unit.Default;
    }

    private async Task<Either<Exception, Unit>> TemplatesAsync(IServiceProvider scoped, CancellationToken cancellationToken)
    {
        var db = scoped.GetRequiredService<IamDbContext>();
        var audit = scoped.GetRequiredService<IAuditLog>();
        var now = clock.GetUtcNow();
        var plans = new List<TemplatePlan>();

        // The system template first: the bootstrap service needs its role.
        foreach (var template in definitions.Templates.Prepend(definitions.AdministratorTemplate()))
        {
            var hash = template.Hash;
            var role = await db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.TemplateId == template.TemplateId, cancellationToken);

            if (role is null)
            {
                if (await db.Set<RoleEntity>().AnyAsync(r => r.RoleId == template.TemplateId, cancellationToken))
                {
                    logger.LogWarning("Role template {Template} is not provisioned: a role with that id exists and is not created from it.", template.TemplateId);
                    continue;
                }

                plans.Add(new TemplatePlan(
                    template.TemplateId,
                    template.IsSystem,
                    new RoleEntity
                    {
                        RoleId = template.TemplateId,
                        DisplayName = template.DisplayName,
                        TemplateId = template.TemplateId,
                        TemplateHash = hash,
                        IsSystem = template.IsSystem,
                        CreatedAt = now,
                        UpdatedAt = now
                    },
                    template.Permissions.Select(p => p.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
                    null,
                    Event("iam.role.created-from-template", template.TemplateId, ("template", template.TemplateId), ("version", hash))));
                continue;
            }

            if (role.TemplateHash == hash)
                continue;

            if (await db.Set<RoleTemplateProposal>().AnyAsync(p => p.TemplateId == template.TemplateId && p.TemplateHash == hash, cancellationToken))
                continue;

            plans.Add(new TemplatePlan(
                template.TemplateId,
                template.IsSystem,
                null,
                [],
                new RoleTemplateProposal
                {
                    Id = Guid.NewGuid(),
                    TemplateId = template.TemplateId,
                    RoleId = role.RoleId,
                    TemplateHash = hash,
                    DisplayName = template.DisplayName,
                    Permissions = JsonSerializer.Serialize(template.Permissions.Select(p => p.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
                    Status = ProposalStatus.Pending,
                    CreatedAt = now
                },
                Event(
                    "iam.role-template.proposal-created", template.TemplateId,
                    ("role", role.RoleId), ("version", hash), ("previousVersion", role.TemplateHash ?? string.Empty))));
        }

        // A fixed key order: the system role first, then by id.
        foreach (var plan in plans.OrderByDescending(p => p.IsSystem).ThenBy(p => p.TemplateId, StringComparer.Ordinal))
        {
            if (plan.Role is { } newRole)
            {
                var roleId = newRole.RoleId;
                db.Add(newRole);
                await SaveInsertAsync(
                    db, $"role '{roleId}'",
                    (read, token) => read.Set<RoleEntity>().AsNoTracking().AnyAsync(r => r.RoleId == roleId, token),
                    cancellationToken);

                // The permission rows are a separate save, and their failure is never a conflict.
                foreach (var permission in plan.Permissions)
                    db.Add(new RolePermission { RoleId = roleId, PermissionId = permission });
                if (plan.Permissions.Count > 0)
                    await db.SaveChangesAsync(cancellationToken);
            }
            else if (plan.Proposal is { } proposal)
            {
                var (templateId, templateHash) = (proposal.TemplateId, proposal.TemplateHash);
                db.Add(proposal);
                await SaveInsertAsync(
                    db, $"proposal '{templateId}/{templateHash}'",
                    (read, token) => read.Set<RoleTemplateProposal>().AsNoTracking().AnyAsync(p => p.TemplateId == templateId && p.TemplateHash == templateHash, token),
                    cancellationToken);
            }
        }

        await SaveRecordsAsync(db, audit, plans.Select(p => p.Event).ToList(), cancellationToken);
        return Unit.Default;
    }

    private sealed record TemplatePlan(
        string TemplateId, bool IsSystem, RoleEntity? Role, List<string> Permissions, RoleTemplateProposal? Proposal, AuditEvent Event);

    private static async Task SaveInsertAsync(
        IamDbContext db, string row, Func<IamDbContext, CancellationToken, Task<bool>> exists, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            throw new SyncInsertFailedException(row, exists, exception);
        }
    }

    // The last save: the records of every change, after the state rows, so a failure here points at the audit store only.
    private static async Task SaveRecordsAsync(IamDbContext db, IAuditLog audit, List<AuditEvent> events, CancellationToken cancellationToken)
    {
        if (events.Count == 0)
            return;

        foreach (var auditEvent in events)
            audit.Record(auditEvent);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static void Apply(CatalogPermission row, PermissionDescriptor descriptor, string hash, DateTimeOffset now)
    {
        row.DisplayName = descriptor.DisplayName;
        row.Group = descriptor.Group;
        row.Dimensions = JsonSerializer.Serialize(descriptor.Dimensions.Select(d => new { id = d.Id, type = d.ValueType.FullName }));
        row.DescriptorHash = hash;
        row.Status = CatalogStatus.Active;
        row.UpdatedAt = now;
    }

    private static AuditEvent Event(string action, string target, params (string Key, string Value)[] details)
        => new(action, target, details.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal)) { Actor = SyncActor };
}

/// <summary>Carries which kind of save failed out of a synchronization step. Never the reported cause of a failed start.</summary>
internal interface ISyncSaveFailure
{
    /// <summary>The database error of the failed save.</summary>
    Exception? Cause { get; }
}

/// <summary>
/// The insert of one catalog permission, role or proposal failed. Deliberately not an <see cref="InvalidOperationException"/>: the
/// transaction coordinator never retries a transient failure below one, and it must keep retrying them.
/// </summary>
internal sealed class SyncInsertFailedException(string row, Func<IamDbContext, CancellationToken, Task<bool>> exists, Exception inner)
    : Exception($"The insert of {row} failed.", inner), ISyncSaveFailure
{
    public string Row { get; } = row;

    public Exception? Cause => InnerException;

    /// <summary>True when a row with this row's own key exists in the context's store.</summary>
    public Func<IamDbContext, CancellationToken, Task<bool>> Exists { get; } = exists;
}

/// <summary>The catalog updates conflicted with a concurrent change of the same rows (never transient: not retried by the coordinator).</summary>
internal sealed class SyncUpdateConflictException(Exception inner)
    : InvalidOperationException("The catalog update conflicted with a concurrent change.", inner), ISyncSaveFailure, IAuditReasonCode
{
    public Exception? Cause => InnerException;

    public string AuditReasonCode => "concurrency-conflict";
}

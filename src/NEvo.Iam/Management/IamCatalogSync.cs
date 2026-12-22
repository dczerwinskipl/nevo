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

    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);
    private static readonly Principal SyncActor = new(PrincipalKind.System, "iam-sync");

    public string Source => options.Value.ApplicationSource;

    /// <summary>
    /// Runs each step once: retries are the transaction coordinator's, never this service's. A failed step fails the host start,
    /// and the following step does not run.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        VerifyManagementPermissions();
        ThrowIfFailed(CatalogOperation, await SyncCatalogAsync(cancellationToken));
        ThrowIfFailed(TemplatesOperation, await ProvisionTemplatesAsync(cancellationToken));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Upserts the registry's descriptors by (source, permission id) and marks this source's absent permissions Missing.</summary>
    public Task<Either<Exception, Unit>> SyncCatalogAsync(CancellationToken cancellationToken)
        => ExecuteAsync(CatalogOperation, CatalogAsync, cancellationToken);

    /// <summary>Creates roles from templates once and proposes changed template definitions.</summary>
    public Task<Either<Exception, Unit>> ProvisionTemplatesAsync(CancellationToken cancellationToken)
        => ExecuteAsync(TemplatesOperation, TemplatesAsync, cancellationToken);

    private static void ThrowIfFailed(string operation, Either<Exception, Unit> result)
        => result.IfLeft(error => throw new InvalidOperationException($"IAM operation '{operation}' failed at startup; the host does not start.", error));

    // Management permissions are classified by id, so the registry must hold the very definitions of the trusted types:
    // an application's permission with a management id must never join iam-administrator.
    private void VerifyManagementPermissions()
    {
        var registry = services.GetRequiredService<IPermissionRegistry>();
        foreach (var descriptor in definitions.ManagementDescriptors)
        {
            if (!registry.Find(descriptor.Id).Match(registered => ReferenceEquals(registered, descriptor), () => false))
                throw new AuthorizationConfigurationException(
                    $"IAM management permission '{descriptor.Id}' is not registered from its IAM definition. Register IAM with UseNevoIam() and do not define that id elsewhere.");
        }
    }

    private async Task<Either<Exception, Unit>> ExecuteAsync(
        string operation, Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> work, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>()
            .ExecuteAsync<IServiceProvider, Unit>(operation, Policy, work, cancellationToken);
    }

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

        foreach (var descriptor in registry.All.OrderBy(d => d.Id.Value, StringComparer.Ordinal))
        {
            var id = descriptor.Id.Value;
            var hash = IamHashing.Hash(descriptor);
            current.Add(id);

            if (!existing.TryGetValue(id, out var row))
            {
                var added = new CatalogPermission { Source = source, PermissionId = id, FirstSeenAt = now };
                Apply(added, descriptor, hash, now);
                db.Add(added);
                audit.Record(Event("iam.catalog.permission-added", id, ("source", source), ("version", hash)));
            }
            else if (row.DescriptorHash != hash || row.Status != CatalogStatus.Active)
            {
                var restored = row.Status == CatalogStatus.Missing;
                var previous = row.DescriptorHash;
                Apply(row, descriptor, hash, now);
                audit.Record(Event(
                    restored ? "iam.catalog.permission-restored" : "iam.catalog.permission-updated",
                    id, ("source", source), ("version", hash), ("previousVersion", previous)));
            }
        }

        foreach (var row in existing.Values.Where(r => !current.Contains(r.PermissionId) && r.Status == CatalogStatus.Active).OrderBy(r => r.PermissionId, StringComparer.Ordinal))
        {
            row.Status = CatalogStatus.Missing;
            row.UpdatedAt = now;
            audit.Record(Event("iam.catalog.permission-missing", row.PermissionId, ("source", source), ("version", row.DescriptorHash)));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    private async Task<Either<Exception, Unit>> TemplatesAsync(IServiceProvider scoped, CancellationToken cancellationToken)
    {
        var db = scoped.GetRequiredService<IamDbContext>();
        var audit = scoped.GetRequiredService<IAuditLog>();
        var now = clock.GetUtcNow();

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

                db.Add(new RoleEntity
                {
                    RoleId = template.TemplateId,
                    DisplayName = template.DisplayName,
                    TemplateId = template.TemplateId,
                    TemplateHash = hash,
                    IsSystem = template.IsSystem,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                foreach (var permission in template.Permissions.Select(p => p.Value).Distinct(StringComparer.Ordinal))
                    db.Add(new RolePermission { RoleId = template.TemplateId, PermissionId = permission });

                audit.Record(Event("iam.role.created-from-template", template.TemplateId, ("template", template.TemplateId), ("version", hash)));
                continue;
            }

            if (role.TemplateHash == hash)
                continue;

            if (await db.Set<RoleTemplateProposal>().AnyAsync(p => p.TemplateId == template.TemplateId && p.TemplateHash == hash, cancellationToken))
                continue;

            db.Add(new RoleTemplateProposal
            {
                Id = Guid.NewGuid(),
                TemplateId = template.TemplateId,
                RoleId = role.RoleId,
                TemplateHash = hash,
                DisplayName = template.DisplayName,
                Permissions = JsonSerializer.Serialize(template.Permissions.Select(p => p.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
                Status = ProposalStatus.Pending,
                CreatedAt = now
            });
            audit.Record(Event(
                "iam.role-template.proposal-created", template.TemplateId,
                ("role", role.RoleId), ("version", hash), ("previousVersion", role.TemplateHash ?? string.Empty)));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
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

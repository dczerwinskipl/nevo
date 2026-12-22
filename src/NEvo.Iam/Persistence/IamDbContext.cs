using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Persistence;

namespace NEvo.Iam;

/// <summary>
/// The single IAM persistence and local transaction boundary (DEC-18). Schema <c>iam</c>; the model is composed from the
/// registered <see cref="IIamModelContributor"/>s plus the NEvo.Audit table (<c>ApplyNevoAudit</c>).
/// It exposes no entity sets: each module reads and writes only its own entities through its own internal stores. Business modules never use it.
/// </summary>
public sealed class IamDbContext : DbContext
{
    private readonly IamModelExtension? _model;

    public IamDbContext(DbContextOptions<IamDbContext> options)
        : base(options)
    {
        _model = options.FindExtension<IamModelExtension>();
    }

    /// <summary>The store this instance was enlisted under by the IAM registration; null when it was not enlisted.</summary>
    internal string? EnlistedStoreKey { get; set; }

    /// <summary>Read-only instances (IDbContextFactory) are never enlisted and never written.</summary>
    internal bool IsReadOnly { get; set; }

    internal string ModelKey => _model?.Key ?? string.Empty;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardSystemRoles();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardSystemRoles();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // A system role (iam-administrator) cannot be deleted or demoted, whoever calls: the rule lives at the persistence boundary.
    // The reserved key is protected whatever the entry claims: a detached stub carries the caller's values as "original" ones.
    private void GuardSystemRoles()
    {
        foreach (var entry in ChangeTracker.Entries<Management.RoleEntity>())
        {
            var role = entry.Entity;
            var reserved = role.RoleId == Management.IamDefinitions.AdministratorTemplateId;
            var demoted = !role.IsSystem || (reserved && role.TemplateId != Management.IamDefinitions.AdministratorTemplateId);
            var forbidden = entry.State switch
            {
                EntityState.Deleted => reserved || entry.OriginalValues.GetValue<bool>(nameof(Management.RoleEntity.IsSystem)),
                EntityState.Modified => demoted && (reserved || entry.OriginalValues.GetValue<bool>(nameof(Management.RoleEntity.IsSystem))),
                EntityState.Added => reserved && demoted,
                _ => false
            };
            if (forbidden)
                throw new IamSystemRoleException(role.RoleId);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(IamPersistence.Schema);
        foreach (var contributor in _model?.Contributors ?? [])
            contributor.Configure(modelBuilder);

        // The append-only audit table of NEvo.Audit.EntityFramework (DEC-22), schema iam.
        modelBuilder.ApplyNevoAudit(schema: IamPersistence.Schema);
    }
}

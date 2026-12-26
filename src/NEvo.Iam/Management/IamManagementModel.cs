using Microsoft.EntityFrameworkCore;

namespace NEvo.Iam.Management;

/// <summary>The management entities of NEvo.Iam (schema <c>iam</c>): catalog, roles, templates, assignments, grants, bootstrap runs.</summary>
internal sealed class IamManagementModelContributor : IIamModelContributor
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CatalogPermission>(e =>
        {
            e.ToTable("CatalogPermissions");
            e.HasKey(p => new { p.Source, p.PermissionId });
            e.Property(p => p.Source).HasMaxLength(200);
            e.Property(p => p.PermissionId).HasMaxLength(200);
            e.Property(p => p.DisplayName).HasMaxLength(400);
            e.Property(p => p.Group).HasMaxLength(200);
            // Concurrency tokens (§7e): every catalog update changes one of them, so two hosts updating the same row conflict.
            // No column is added.
            e.Property(p => p.DescriptorHash).HasMaxLength(64).IsConcurrencyToken();
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
        });

        modelBuilder.Entity<RoleEntity>(e =>
        {
            e.ToTable("IamRoles");
            e.HasKey(r => r.RoleId);
            e.Property(r => r.RoleId).HasMaxLength(200);
            e.Property(r => r.DisplayName).HasMaxLength(400);
            e.Property(r => r.TemplateId).HasMaxLength(200);
            e.Property(r => r.TemplateHash).HasMaxLength(64);
            e.Property(r => r.Revision).IsConcurrencyToken();
            e.HasIndex(r => r.TemplateId);
        });

        modelBuilder.Entity<RolePermission>(e =>
        {
            e.ToTable("IamRolePermissions");
            e.HasKey(p => new { p.RoleId, p.PermissionId });
            e.Property(p => p.RoleId).HasMaxLength(200);
            e.Property(p => p.PermissionId).HasMaxLength(200);
            e.HasOne<RoleEntity>().WithMany().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoleTemplateProposal>(e =>
        {
            e.ToTable("RoleTemplateProposals");
            e.HasKey(p => p.Id);
            e.Property(p => p.TemplateId).HasMaxLength(200);
            e.Property(p => p.RoleId).HasMaxLength(200);
            e.Property(p => p.TemplateHash).HasMaxLength(64);
            e.Property(p => p.DisplayName).HasMaxLength(400);
            // A concurrency token (§7e): a dismissal cannot overwrite an applied proposal, nor the reverse. No column is added.
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
            // The record's own business identity: one proposal per template definition.
            e.HasIndex(p => new { p.TemplateId, p.TemplateHash }).IsUnique();
        });

        modelBuilder.Entity<RoleAssignmentEntity>(e =>
        {
            e.ToTable("RoleAssignments");
            e.HasKey(a => a.AssignmentId);
            e.Property(a => a.SubjectKind).HasMaxLength(20);
            e.Property(a => a.SubjectId).HasMaxLength(400);
            e.Property(a => a.RoleId).HasMaxLength(200);
            e.Property(a => a.Provenance).HasMaxLength(400);
            e.HasIndex(a => new { a.SubjectKind, a.SubjectId });
            e.HasOne<RoleEntity>().WithMany().HasForeignKey(a => a.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DirectGrantEntity>(e =>
        {
            e.ToTable("DirectGrants");
            e.HasKey(g => g.GrantId);
            e.Property(g => g.SubjectKind).HasMaxLength(20);
            e.Property(g => g.SubjectId).HasMaxLength(400);
            e.Property(g => g.PermissionId).HasMaxLength(200);
            e.Property(g => g.Provenance).HasMaxLength(400);
            e.HasIndex(g => new { g.SubjectKind, g.SubjectId });
        });

        modelBuilder.Entity<BootstrapRunEntity>(e =>
        {
            e.ToTable("BootstrapRuns");
            e.HasKey(r => r.Nonce);
            e.Property(r => r.Nonce).HasMaxLength(200);
            e.Property(r => r.SubjectKind).HasMaxLength(20);
            e.Property(r => r.SubjectId).HasMaxLength(400);
            e.HasIndex(r => new { r.SubjectKind, r.SubjectId });
        });
    }
}

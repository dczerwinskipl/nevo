using Microsoft.EntityFrameworkCore;

namespace NEvo.Audit.EntityFramework;

public static class AuditModelBuilderExtensions
{
    internal const string AuditEntityAnnotation = "NEvo:Audit:Record";

    /// <summary>
    /// Maps the append-only audit table in this context's model. Call it from <c>OnModelCreating</c>, so the host's migrations
    /// include the table.
    /// </summary>
    public static ModelBuilder ApplyNevoAudit(this ModelBuilder modelBuilder, string table = "audit_records", string? schema = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<AuditRecord>(entity =>
        {
            entity.ToTable(table, schema);
            entity.HasAnnotation(AuditEntityAnnotation, true);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Operation).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Action).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.Source).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.ActorKind).HasMaxLength(32);
            entity.Property(e => e.ActorId).HasMaxLength(256);
            entity.Property(e => e.Target).HasMaxLength(512);
            entity.Property(e => e.ReasonCode).HasMaxLength(128);
            entity.Property(e => e.MessageId).HasMaxLength(64);
            entity.Property(e => e.CorrelationId).HasMaxLength(256);
            entity.Property(e => e.CausationId).HasMaxLength(256);
            entity.Property(e => e.ApplicationContext).HasMaxLength(256);
            entity.HasIndex(e => e.OperationId);
            entity.HasIndex(e => new { e.ActorKind, e.ActorId });
        });
        return modelBuilder;
    }
}

public static class AuditDbContextExtensions
{
    /// <summary>The audit trail of this context: a read-only, untracked query.</summary>
    public static IQueryable<AuditRecord> AuditRecords(this DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Model.FindEntityType(typeof(AuditRecord)) is null)
        {
            throw new InvalidOperationException(
                $"'{context.GetType().Name}' does not map the audit table: call modelBuilder.ApplyNevoAudit() in OnModelCreating.");
        }

        return context.Set<AuditRecord>().AsNoTracking();
    }
}

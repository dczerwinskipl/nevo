using Microsoft.EntityFrameworkCore;

namespace NEvo.Iam.Persistence;

/// <summary>An append-only security audit record (DEC-16). Never updated or deleted through IAM.</summary>
internal sealed class IamAuditRecordEntity
{
    public Guid Id { get; set; }

    public Guid OperationId { get; set; }

    public Guid? ParentOperationId { get; set; }

    public string Operation { get; set; } = default!;

    public IamAuditOutcome Outcome { get; set; }

    public string? ActorKind { get; set; }

    public string? ActorId { get; set; }

    public string? Affected { get; set; }

    public string? ReasonCode { get; set; }

    /// <summary>Redacted details, serialized as JSON.</summary>
    public string? Details { get; set; }

    public string? MessageId { get; set; }

    public string? CorrelationId { get; set; }

    public string? CausationId { get; set; }

    public string? ApplicationContext { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}

/// <summary>Registers the audit record entity in <see cref="IamDbContext"/>.</summary>
internal sealed class IamAuditModelContributor : IIamModelContributor
{
    public const string TableName = "AuditRecords";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IamAuditRecordEntity>(entity =>
        {
            entity.ToTable(TableName, IamPersistence.Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Operation).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.ActorKind).HasMaxLength(32);
            entity.Property(e => e.ActorId).HasMaxLength(256);
            entity.Property(e => e.Affected).HasMaxLength(512);
            entity.Property(e => e.ReasonCode).HasMaxLength(128);
            entity.Property(e => e.MessageId).HasMaxLength(64);
            entity.Property(e => e.CorrelationId).HasMaxLength(256);
            entity.Property(e => e.CausationId).HasMaxLength(256);
            entity.Property(e => e.ApplicationContext).HasMaxLength(256);

            // Non-unique lookup indexes (DEC-15): the subject pair is never unique on audit records.
            entity.HasIndex(e => e.OperationId);
            entity.HasIndex(e => new { e.ActorKind, e.ActorId });
        });
    }
}

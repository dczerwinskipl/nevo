using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NEvo.Core;
using NEvo.Messaging.EntityFramework.Configurations;

namespace NEvo.Messaging.EntityFramework;

public static class OperationModelBuilderExtensions
{
    public static ModelBuilder ApplyOperationConfiguration(this ModelBuilder modelBuilder, string? schema = null)
    {
        Check.Null(modelBuilder);
        var resolvedSchema = schema is null ? ModelBuilderExtensions.DefaultSchema : ModelBuilderExtensions.ValidateSchema(schema);
        modelBuilder.ApplyConfiguration(new OperationEntityTypeConfiguration(resolvedSchema));
        return modelBuilder;
    }
}

internal sealed class OperationEntityTypeConfiguration(string schema) : IEntityTypeConfiguration<OperationRow>
{
    public void Configure(EntityTypeBuilder<OperationRow> builder)
    {
        builder.ToTable("Operations", schema);
        builder.HasKey(x => new { x.Caller, x.OperationId });
        builder.Property(x => x.Caller).IsRequired().HasMaxLength(256);
        builder.Property(x => x.OperationId).IsRequired();
        builder.Property(x => x.Fingerprint).IsRequired().HasMaxLength(64);
        builder.Property(x => x.ExpiresAt)
            .IsRequired()
            .HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.Property(x => x.Detail);
        builder.Property(x => x.Result);
        builder.HasIndex(x => x.ExpiresAt);
    }
}

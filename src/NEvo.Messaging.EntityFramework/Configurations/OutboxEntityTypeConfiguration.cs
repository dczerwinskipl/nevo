using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Configurations;

public class OutboxEntityTypeConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public const string DefaultSchema = "nEvo";

    private readonly string _schema;

    public OutboxEntityTypeConfiguration() : this(DefaultSchema)
    {
    }

    public OutboxEntityTypeConfiguration(string schema)
    {
        _schema = ModelBuilderExtensions.ValidateSchema(schema);
    }

    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages", _schema);
        builder.HasKey(x => x.MessageId);
        builder.Property(x => x.Order).ValueGeneratedOnAdd();
        builder.HasIndex(x => new { x.Status, x.Partition, x.Order });
        builder.HasIndex(x => new { x.Status, x.Order });
        builder.Property(x => x.MessageType).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Payload).HasMaxLength(int.MaxValue).IsRequired();
        builder.Property(x => x.Headers).IsRequired();
        builder.Property(x => x.PartitionKey).HasMaxLength(255).IsRequired(false);
    }
}

using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Configurations;

public class OutboxEntityTypeConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    private readonly string _schema;

    public OutboxEntityTypeConfiguration() : this(ModelBuilderExtensions.DefaultSchema)
    {
    }

    public OutboxEntityTypeConfiguration(string schema)
    {
        _schema = ModelBuilderExtensions.ValidateSchema(schema);
    }

    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages", _schema);
        builder.HasKey(x => new { x.MessageId, x.Receiver });
        builder.Property(x => x.Receiver).HasMaxLength(255).IsRequired();
        // The application sets the order; a database does not generate it at the time of publishing.
        builder.Property(x => x.Order).HasColumnName("Sequence").ValueGeneratedNever();
        builder.HasIndex(x => new { x.Status, x.Partition, x.Order });
        builder.HasIndex(x => new { x.Status, x.Receiver, x.Order });
        builder.HasIndex(x => new { x.Receiver, x.PartitionKey, x.Order });
        builder.Property(x => x.MessageType).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Payload).HasMaxLength(int.MaxValue).IsRequired();
        builder.Property(x => x.Headers).IsRequired();
        builder.Property(x => x.PartitionKey).HasMaxLength(255).IsRequired(false);
    }
}

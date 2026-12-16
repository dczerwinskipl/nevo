using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Configurations;

public class InboxEntityTypeConfiguration : IEntityTypeConfiguration<InboxProcessedMessage>, IEntityTypeConfiguration<InboxProcessedHandler>
{
    public const string DefaultSchema = "nEvo";

    private readonly string _schema;

    public InboxEntityTypeConfiguration() : this(DefaultSchema)
    {
    }

    public InboxEntityTypeConfiguration(string schema)
    {
        _schema = ModelBuilderExtensions.ValidateSchema(schema);
    }

    public void Configure(EntityTypeBuilder<InboxProcessedMessage> builder)
    {
        builder.ToTable("InboxProcessedMessages", _schema);
        builder.HasKey(x => x.MessageId);
        builder.Property(x => x.ProcessedAt).IsRequired();
        builder.HasIndex(x => x.ProcessedAt);
    }

    public void Configure(EntityTypeBuilder<InboxProcessedHandler> builder)
    {
        builder.ToTable("InboxProcessedHandlers", _schema);
        builder.HasKey(x => new { x.MessageId, x.HandlerKey });
        builder.Property(x => x.ProcessedAt).IsRequired();
        builder.HasIndex(x => x.ProcessedAt);
    }
}

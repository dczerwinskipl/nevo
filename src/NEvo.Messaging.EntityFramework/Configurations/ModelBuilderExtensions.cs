using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Configurations;

public static class ModelBuilderExtensions
{
    internal const string DefaultSchema = "nEvo";

    public static ModelBuilder ApplyInboxConfiguration(this ModelBuilder modelBuilder, string schema = DefaultSchema)
    {
        var configuration = new InboxEntityTypeConfiguration(schema);
        modelBuilder.ApplyConfiguration<InboxProcessedMessage>(configuration);
        modelBuilder.ApplyConfiguration<InboxProcessedHandler>(configuration);
        return modelBuilder;
    }

    public static ModelBuilder ApplyOutboxConfiguration(this ModelBuilder modelBuilder, string schema = DefaultSchema)
    {
        var configuration = new OutboxEntityTypeConfiguration(schema);
        modelBuilder.ApplyConfiguration(configuration);
        return modelBuilder;
    }

    internal static string ValidateSchema(string? schema)
    {
        if (string.IsNullOrWhiteSpace(schema))
        {
            throw new ArgumentException("Schema must not be null, empty or whitespace.", nameof(schema));
        }

        return schema;
    }
}

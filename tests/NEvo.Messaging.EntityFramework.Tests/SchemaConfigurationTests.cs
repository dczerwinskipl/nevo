using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class SchemaConfigurationTests
{
    private static readonly (Type Type, string Table)[] Entities =
    [
        (typeof(InboxProcessedMessage), "InboxProcessedMessages"),
        (typeof(InboxProcessedHandler), "InboxProcessedHandlers"),
        (typeof(OutboxMessage), "OutboxMessages"),
    ];

    private sealed class SchemaCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), ((SchemaDbContext)context).Schema, designTime);
    }

    private sealed class SchemaDbContext(DbContextOptions<SchemaDbContext> options, string? schema) : DbContext(options)
    {
        public string? Schema => schema;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            if (schema is null)
            {
                modelBuilder.ApplyInboxConfiguration().ApplyOutboxConfiguration();
            }
            else
            {
                modelBuilder.ApplyInboxConfiguration(schema).ApplyOutboxConfiguration(schema);
            }
        }
    }

    private static IModel BuildModel(string? schema)
    {
        var options = new DbContextOptionsBuilder<SchemaDbContext>().UseSqlite("DataSource=:memory:").ReplaceService<IModelCacheKeyFactory, SchemaCacheKeyFactory>().Options;
        using var context = new SchemaDbContext(options, schema);
        return context.GetService<IDesignTimeModel>().Model;
    }

    [Fact]
    public void DefaultSchemaIsNEvo()
    {
        var model = BuildModel(null);
        foreach (var (type, table) in Entities)
        {
            var entity = model.FindEntityType(type)!;
            entity.GetSchema().Should().Be("nEvo");
            entity.GetTableName().Should().Be(table);
        }
    }

    [Fact]
    public void CustomSchemaIsAppliedToAllEntities()
    {
        var model = BuildModel("messaging");
        foreach (var (type, table) in Entities)
        {
            var entity = model.FindEntityType(type)!;
            entity.GetSchema().Should().Be("messaging");
            entity.GetTableName().Should().Be(table);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void InvalidSchemaIsRejected(string? schema)
    {
        var builder = new ModelBuilder();
        var inbox = () => builder.ApplyInboxConfiguration(schema!);
        var outbox = () => builder.ApplyOutboxConfiguration(schema!);
        inbox.Should().Throw<ArgumentException>();
        outbox.Should().Throw<ArgumentException>();
    }
}

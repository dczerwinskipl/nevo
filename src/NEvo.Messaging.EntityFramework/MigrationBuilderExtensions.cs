using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;
using NEvo.Core;
using NEvo.Messaging.EntityFramework.Configurations;

namespace NEvo.Messaging.EntityFramework;

public static class MigrationBuilderExtensions
{
    private const string SqlServer = "Microsoft.EntityFrameworkCore.SqlServer";
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string Table = "OutboxMessages";

    /// <summary>
    /// Upgrades the <c>OutboxMessages</c> table of the former mapping to the one of
    /// <see cref="ModelBuilderExtensions.ApplyOutboxConfiguration"/>, keeping its rows, their state and their order.
    /// Replaces the operations EF generates for that table. There is no way back.
    /// </summary>
    /// <param name="migrationBuilder">The builder of the migration. Its target model has to be the current one.</param>
    /// <param name="schema">The schema passed to <c>ApplyOutboxConfiguration</c>.</param>
    /// <param name="clusteredByOrder">
    /// SQL Server only: a nonclustered primary key and a clustered index on status, partition and order. The model has to
    /// say the same.
    /// </param>
    /// <exception cref="NotSupportedException">The provider is neither SQL Server nor SQLite.</exception>
    public static MigrationBuilder UpgradeNevoOutbox(this MigrationBuilder migrationBuilder, string schema = ModelBuilderExtensions.DefaultSchema, bool clusteredByOrder = false)
    {
        Check.Null(migrationBuilder);
        ModelBuilderExtensions.ValidateSchema(schema);
        var update = CopyRows(migrationBuilder.ActiveProvider, schema);

        // Added as nullable and filled before they become required, so no column keeps a default the model does not have.
        migrationBuilder.AddColumn<long>("Sequence", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<string>("Receiver", Table, schema: schema, maxLength: 255, nullable: true);
        migrationBuilder.AddColumn<int>("Attempts", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<int>("Deferrals", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<DateTime>("NextAttemptAt", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<string>("LastError", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<Guid>("LeaseId", Table, schema: schema, nullable: true);
        migrationBuilder.AddColumn<DateTime>("LeasedUntil", Table, schema: schema, nullable: true);

        migrationBuilder.Sql(update);

        migrationBuilder.AlterColumn<long>("Sequence", Table, schema: schema, nullable: false, oldClrType: typeof(long), oldNullable: true);
        migrationBuilder.AlterColumn<string>("Receiver", Table, schema: schema, maxLength: 255, nullable: false,
            oldClrType: typeof(string), oldMaxLength: 255, oldNullable: true);
        migrationBuilder.AlterColumn<int>("Attempts", Table, schema: schema, nullable: false, oldClrType: typeof(int), oldNullable: true);
        migrationBuilder.AlterColumn<int>("Deferrals", Table, schema: schema, nullable: false, oldClrType: typeof(int), oldNullable: true);

        migrationBuilder.DropIndex("IX_OutboxMessages_Status_Partition_Order", Table, schema);
        migrationBuilder.DropIndex("IX_OutboxMessages_Status_Order", Table, schema);
        migrationBuilder.DropPrimaryKey("PK_OutboxMessages", Table, schema);
        migrationBuilder.DropColumn("Order", Table, schema);

        // A clustered index comes first, so that SQL Server does not rebuild the others for it.
        if (clusteredByOrder)
        {
            CreateOrderIndex().Annotation("SqlServer:Clustered", true);
            AddKey().Annotation("SqlServer:Clustered", false);
        }
        else
        {
            AddKey();
            CreateOrderIndex();
        }

        migrationBuilder.CreateIndex("IX_OutboxMessages_Status_Receiver_Sequence", Table, ["Status", "Receiver", "Sequence"], schema);
        migrationBuilder.CreateIndex("IX_OutboxMessages_Receiver_PartitionKey_Sequence", Table, ["Receiver", "PartitionKey", "Sequence"], schema);

        return migrationBuilder;

        OperationBuilder<AddPrimaryKeyOperation> AddKey()
            => migrationBuilder.AddPrimaryKey("PK_OutboxMessages", Table, ["MessageId", "Receiver"], schema);

        OperationBuilder<CreateIndexOperation> CreateOrderIndex()
            => migrationBuilder.CreateIndex("IX_OutboxMessages_Status_Partition_Sequence", Table, ["Status", "Partition", "Sequence"], schema);
    }

    private static string CopyRows(string? provider, string schema)
    {
        const string values = "[Sequence] = [Order], [Receiver] = '', [Attempts] = 0, [Deferrals] = 0";

        return provider switch
        {
            // A generated script joins the statements into one text, so each ends with a semicolon.
            // EXEC: an idempotent script must not fail to compile once the column Order is gone.
            SqlServer => $"EXEC(N'{$"UPDATE [{schema.Replace("]", "]]")}].[{Table}] SET {values}".Replace("'", "''")}');",
            // SQLite has no schemas; it reads the brackets as quotes.
            Sqlite => $"UPDATE [{Table}] SET {values};",
            _ => throw new NotSupportedException($"UpgradeNevoOutbox supports SQL Server and SQLite, not '{provider}'.")
        };
    }
}

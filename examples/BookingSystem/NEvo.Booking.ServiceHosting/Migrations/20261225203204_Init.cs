using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NEvo.Booking.ServiceHosting.Migrations
{
    /// <inheritdoc />
    public partial class Init : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "nEvo");

            migrationBuilder.CreateTable(
                name: "InboxProcessedHandlers",
                schema: "nEvo",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HandlerKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxProcessedHandlers", x => new { x.MessageId, x.HandlerKey });
                });

            migrationBuilder.CreateTable(
                name: "InboxProcessedMessages",
                schema: "nEvo",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxProcessedMessages", x => x.MessageId);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                schema: "nEvo",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Receiver = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", maxLength: 2147483647, nullable: false),
                    MessageType = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Headers = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PartitionKey = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Partition = table.Column<int>(type: "int", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    Deferrals = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeasedUntil = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => new { x.MessageId, x.Receiver });
                });

            migrationBuilder.CreateIndex(
                name: "IX_InboxProcessedHandlers_ProcessedAt",
                schema: "nEvo",
                table: "InboxProcessedHandlers",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_InboxProcessedMessages_ProcessedAt",
                schema: "nEvo",
                table: "InboxProcessedMessages",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Receiver_PartitionKey_Sequence",
                schema: "nEvo",
                table: "OutboxMessages",
                columns: new[] { "Receiver", "PartitionKey", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Status_Partition_Sequence",
                schema: "nEvo",
                table: "OutboxMessages",
                columns: new[] { "Status", "Partition", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Status_Receiver_Sequence",
                schema: "nEvo",
                table: "OutboxMessages",
                columns: new[] { "Status", "Receiver", "Sequence" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InboxProcessedHandlers",
                schema: "nEvo");

            migrationBuilder.DropTable(
                name: "InboxProcessedMessages",
                schema: "nEvo");

            migrationBuilder.DropTable(
                name: "OutboxMessages",
                schema: "nEvo");
        }
    }
}

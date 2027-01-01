using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NEvo.Booking.RoomManagement.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UserOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn("Version", "Rooms", "rooms");
            migrationBuilder.AddColumn<Guid>("Version", "Rooms", schema: "rooms",
                nullable: false, defaultValueSql: "NEWID()");

            migrationBuilder.DropColumn("Version", "Hotels", "rooms");
            migrationBuilder.AddColumn<Guid>("Version", "Hotels", schema: "rooms",
                nullable: false, defaultValueSql: "NEWID()");

            migrationBuilder.CreateTable(
                name: "UserOperations",
                schema: "rooms",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    HotelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    State = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserOperations", x => new { x.UserId, x.OperationId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserOperations_ExpiresAt",
                schema: "rooms",
                table: "UserOperations",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserOperations",
                schema: "rooms");

            migrationBuilder.DropColumn("Version", "Rooms", "rooms");
            migrationBuilder.AddColumn<int>("Version", "Rooms", schema: "rooms",
                nullable: false, defaultValue: 0);

            migrationBuilder.DropColumn("Version", "Hotels", "rooms");
            migrationBuilder.AddColumn<int>("Version", "Hotels", schema: "rooms",
                nullable: false, defaultValue: 0);
        }
    }
}

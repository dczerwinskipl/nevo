using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NEvo.Booking.Reservations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UserOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn("Version", "Reservations", "reservations");
            migrationBuilder.AddColumn<Guid>("Version", "Reservations", schema: "reservations",
                nullable: false, defaultValueSql: "NEWID()");

            migrationBuilder.CreateTable(
                name: "UserOperations",
                schema: "reservations",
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
                schema: "reservations",
                table: "UserOperations",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserOperations",
                schema: "reservations");

            migrationBuilder.DropColumn("Version", "Reservations", "reservations");
            migrationBuilder.AddColumn<int>("Version", "Reservations", schema: "reservations",
                nullable: false, defaultValue: 0);
        }
    }
}

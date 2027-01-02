using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NEvo.Booking.Availability.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Init : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "availability");

            migrationBuilder.CreateTable(
                name: "KnownRooms",
                schema: "availability",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HotelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnownRooms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Claims",
                schema: "availability",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HoldId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HoldEndsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    End = table.Column<DateOnly>(type: "date", nullable: false),
                    Start = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Claims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Claims_KnownRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "availability",
                        principalTable: "KnownRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Maintenances",
                schema: "availability",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    End = table.Column<DateOnly>(type: "date", nullable: false),
                    Start = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Maintenances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Maintenances_KnownRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "availability",
                        principalTable: "KnownRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Claims_HoldId",
                schema: "availability",
                table: "Claims",
                column: "HoldId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Claims_ReservationId",
                schema: "availability",
                table: "Claims",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_Claims_RoomId",
                schema: "availability",
                table: "Claims",
                column: "RoomId");

            migrationBuilder.CreateIndex(
                name: "IX_KnownRooms_HotelId",
                schema: "availability",
                table: "KnownRooms",
                column: "HotelId");

            migrationBuilder.CreateIndex(
                name: "IX_Maintenances_RoomId",
                schema: "availability",
                table: "Maintenances",
                column: "RoomId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Claims",
                schema: "availability");

            migrationBuilder.DropTable(
                name: "Maintenances",
                schema: "availability");

            migrationBuilder.DropTable(
                name: "KnownRooms",
                schema: "availability");
        }
    }
}

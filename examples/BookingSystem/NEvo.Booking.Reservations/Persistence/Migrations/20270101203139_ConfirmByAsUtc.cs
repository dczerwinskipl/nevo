using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NEvo.Booking.Reservations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ConfirmByAsUtc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The new type keeps the date and time and drops the offset, so the stored values are turned to UTC first.
            migrationBuilder.Sql(
                """
                UPDATE [reservations].[Reservations]
                SET [ConfirmBy] = SWITCHOFFSET([ConfirmBy], 0), [ProposedConfirmBy] = SWITCHOFFSET([ProposedConfirmBy], 0)
                """);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ProposedConfirmBy",
                schema: "reservations",
                table: "Reservations",
                type: "datetime2",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ConfirmBy",
                schema: "reservations",
                table: "Reservations",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ProposedConfirmBy",
                schema: "reservations",
                table: "Reservations",
                type: "datetimeoffset",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime2",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ConfirmBy",
                schema: "reservations",
                table: "Reservations",
                type: "datetimeoffset",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");
        }
    }
}

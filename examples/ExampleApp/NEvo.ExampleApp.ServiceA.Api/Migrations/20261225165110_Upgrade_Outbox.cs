using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore.Migrations;
using NEvo.Messaging.EntityFramework;

#nullable disable

namespace NEvo.ExampleApp.ServiceA.Api.Migrations
{
    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public partial class Upgrade_Outbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.UpgradeNevoOutbox(clusteredByOrder: true);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("The outbox upgrade cannot be undone.");
    }
}

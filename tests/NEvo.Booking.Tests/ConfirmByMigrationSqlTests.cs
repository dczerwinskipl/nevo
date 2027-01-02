using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests;

/// <summary>The reservations of a database from before the times to confirm were stored as UTC.</summary>
public sealed class ConfirmByMigrationSqlTests
{
    private const string Before = "20270101120000_RemoveUserOperations";

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Migrate_TimesStoredWithAnOffset_KeepTheirInstants()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var db = new ReservationsDbContext(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer(database.ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            // A test process starts many hosts, each with its own EF service provider.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);
        await db.GetService<IMigrator>().MigrateAsync(Before);
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO [reservations].[Reservations]
                 ([Id], [HotelId], [RoomId], [HoldId], [ConfirmBy], [Status], [Version], [Start], [End],
                  [ProposedHoldId], [ProposedConfirmBy], [ProposedStart], [ProposedEnd])
             VALUES ({id}, {Guid.NewGuid()}, {Guid.NewGuid()}, {Guid.NewGuid()}, '2030-03-01T14:00:00.1234567+02:00', 'Pending',
                 {Guid.NewGuid()}, '2030-03-10', '2030-03-12', {Guid.NewGuid()}, '2030-03-01T08:30:00-05:00', '2030-03-20', '2030-03-22')
             """);

        // Act
        await db.Database.MigrateAsync();

        // Assert
        var reservation = await db.Reservations.SingleAsync(x => x.Id == new ReservationId(id));
        reservation.ConfirmBy.Should().Be(new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero).AddTicks(1234567));
        reservation.Proposal!.ConfirmBy.Should().Be(new DateTimeOffset(2030, 3, 1, 13, 30, 0, TimeSpan.Zero));
    }
}

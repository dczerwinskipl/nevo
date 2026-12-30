using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability;

// Each handler saves by itself, so that a lost race is the result of the handler and not a failure of the commit.

public sealed class HoldRoomHandler(AvailabilityDbContext db, TimeProvider clock) : ICommandHandler<HoldRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(HoldRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (command.Duration <= TimeSpan.Zero)
        {
            return new ArgumentException($"A hold needs a positive duration, not {command.Duration}.");
        }

        var roomId = new RoomId(command.RoomId);
        var room = await db.RoomsWithClaims.SingleOrDefaultAsync(x => x.Id == roomId, cancellationToken);
        if (room is null)
        {
            return Refusals.RoomUnknown.ToException();
        }

        var holdId = new HoldId(command.HoldId);
        var reservationId = new ReservationId(command.ReservationId);
        var hotelId = new HotelId(command.HotelId);

        // The sender has checked its period with its own rules, so an invalid one is its fault and not a business "no".
        return await Period.Create(command.Start, command.End)
            .MapLeft(refusal => (Exception)new ArgumentException(refusal.Message))
            .Bind(period => room
                .Hold(holdId, reservationId, hotelId, period, command.Duration, clock.GetUtcNow())
                .MapLeft(RefusalExtensions.ToException))
            .BindAsync(_ => db.SaveRoomAsync(cancellationToken));
    }
}

public sealed class ConfirmClaimHandler(AvailabilityDbContext db, TimeProvider clock) : ICommandHandler<ConfirmClaim>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ConfirmClaim command, IMessageContext context, CancellationToken cancellationToken)
    {
        var holdId = new HoldId(command.HoldId);
        var room = await db.FindRoomOfHoldAsync(holdId, cancellationToken);
        if (room is null)
        {
            return Refusals.HoldExpired.ToException();
        }

        return await room.ConfirmClaim(holdId, clock.GetUtcNow())
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(_ => db.SaveRoomAsync(cancellationToken));
    }
}

public sealed class ReleaseHoldHandler(AvailabilityDbContext db) : ICommandHandler<ReleaseHold>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ReleaseHold command, IMessageContext context, CancellationToken cancellationToken)
    {
        var holdId = new HoldId(command.HoldId);
        var room = await db.FindRoomOfHoldAsync(holdId, cancellationToken);
        if (room is null)
        {
            return unit;
        }

        room.ReleaseHold(holdId);
        return await db.SaveRoomAsync(cancellationToken);
    }
}

internal static class HoldLookup
{
    public static async Task<Room?> FindRoomOfHoldAsync(this AvailabilityDbContext db, HoldId holdId, CancellationToken cancellationToken)
    {
        var roomId = await db.Rooms
            .Where(room => room.Claims.Any(claim => claim.HoldId == holdId))
            .Select(room => (RoomId?)room.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (roomId is null)
        {
            return null;
        }

        return await db.RoomsWithClaims.SingleAsync(room => room.Id == roomId, cancellationToken);
    }
}

using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability;

// Each handler saves by itself, so that a lost race comes back to the sender as a refusal and not as a failure of the commit.

public sealed class HoldRoomHandler(AvailabilityDbContext db, TimeProvider clock) : ICommandHandler<HoldRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(HoldRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (command.Duration <= TimeSpan.Zero)
        {
            return new ArgumentException($"A hold needs a positive duration, not {command.Duration}.");
        }

        var room = await db.RoomsWithClaims.SingleOrDefaultAsync(x => x.Id == command.RoomId, cancellationToken);
        if (room is null)
        {
            return Refusals.RoomUnknown.ToException();
        }

        // The sender has checked its period with its own rules, so an invalid one is its fault and not a business "no".
        return await Period.Create(command.Start, command.End)
            .MapLeft(refusal => (Exception)new ArgumentException(refusal.Message))
            .Bind(period => room
                .Hold(command.HoldId, command.ReservationId, command.HotelId, period, command.Duration, clock.GetUtcNow())
                .MapLeft(RefusalTranslation.ToException))
            .BindAsync(_ => db.SaveRoomAsync(cancellationToken));
    }
}

public sealed class ConfirmClaimHandler(AvailabilityDbContext db, TimeProvider clock) : ICommandHandler<ConfirmClaim>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ConfirmClaim command, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.FindRoomOfHoldAsync(command.HoldId, cancellationToken);
        if (room is null)
        {
            return Refusals.HoldExpired.ToException();
        }

        return await room.ConfirmClaim(command.HoldId, clock.GetUtcNow())
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(_ => db.SaveRoomAsync(cancellationToken));
    }
}

public sealed class ReleaseHoldHandler(AvailabilityDbContext db) : ICommandHandler<ReleaseHold>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ReleaseHold command, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.FindRoomOfHoldAsync(command.HoldId, cancellationToken);
        if (room is null)
        {
            return unit;
        }

        room.ReleaseHold(command.HoldId);
        return await db.SaveRoomAsync(cancellationToken);
    }
}

internal static class HoldLookup
{
    public static async Task<Room?> FindRoomOfHoldAsync(this AvailabilityDbContext db, Guid holdId, CancellationToken cancellationToken)
    {
        var roomId = await db.Rooms
            .Where(room => room.Claims.Any(claim => claim.HoldId == holdId))
            .Select(room => (Guid?)room.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return roomId is null ? null : await db.RoomsWithClaims.SingleAsync(room => room.Id == roomId, cancellationToken);
    }
}

using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.UseCases;

// The handler saves by itself, so that a lost race is the result of the handler and not a failure of the commit.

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

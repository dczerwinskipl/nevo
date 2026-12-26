using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Outbox;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations;

// The days are whole, and the last one is free.

/// <summary>The caller chooses the id of the new reservation.</summary>
[RequirePermission<ManageReservations>]
public sealed record ReserveRoom(Guid ReservationId, Guid HotelId, Guid RoomId, DateOnly Start, DateOnly End) : Command;

/// <summary>Proposes another period, which must have no day in common with the one the reservation holds.</summary>
[RequirePermission<ManageReservations>]
public sealed record ChangeReservationPeriod(Guid ReservationId, DateOnly Start, DateOnly End) : Command;

[RequirePermission<ManageReservations>]
public sealed record WithdrawPeriodChange(Guid ReservationId) : Command;

/// <summary>Confirms the reservation, or its changed period.</summary>
[RequirePermission<ManageReservations>]
public sealed record ConfirmReservation(Guid ReservationId) : Command;

[RequirePermission<ManageReservations>]
public sealed record CancelReservation(Guid ReservationId) : Command;

// Every handler saves before it sends or publishes: an own error or a lost race is found before anything happens in another module.

public sealed class ReserveRoomHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IOptions<ReservationOptions> options, TimeProvider clock)
    : ICommandHandler<ReserveRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ReserveRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (await db.Reservations.AnyAsync(reservation => reservation.Id == command.ReservationId, cancellationToken))
        {
            return Refusals.ReservationAlreadyMade.ToException();
        }

        var holdId = Guid.NewGuid();
        var timeToConfirm = options.Value.TimeToConfirm;
        return await Period.Create(command.Start, command.End)
            .Bind(period => Reservation.Reserve(
                command.ReservationId, command.HotelId, command.RoomId, period, holdId, timeToConfirm, clock.GetUtcNow()))
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(async reservation =>
            {
                db.Reservations.Add(reservation);
                await db.SaveChangesAsync(cancellationToken);

                // The other module is asked last.
                return await commands.HoldAsync(
                    new HoldRoom(holdId, reservation.Id, reservation.HotelId, reservation.RoomId, command.Start, command.End, timeToConfirm),
                    () => UnitExt.DefaultEitherTask,
                    cancellationToken);
            });
    }
}

public sealed class ChangeReservationPeriodHandler(
    IAuthorizer authorizer, ReservationsDbContext db, ICommandDispatcher commands, IEventPublisher events,
    IOptions<ReservationOptions> options, TimeProvider clock)
    : ICommandHandler<ChangeReservationPeriod>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeReservationPeriod command, IMessageContext context, CancellationToken cancellationToken)
    {
        var holdId = Guid.NewGuid();
        var timeToConfirm = options.Value.TimeToConfirm;
        return authorizer.LoadForChangeAsync(db, command.ReservationId, cancellationToken)
            .BindAsync(reservation => Period.Create(command.Start, command.End)
                .Bind(period => reservation.ProposePeriod(period, holdId, timeToConfirm, clock.GetUtcNow()))
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(earlier => db.SaveReservationAsync(cancellationToken)
                    // The new period is held before an earlier proposal is given up. The other way round, a proposal that shares
                    // a day with the earlier one would be accepted in one host and refused between services.
                    .BindAsync(_ => commands.HoldAsync(
                        new HoldRoom(holdId, reservation.Id, reservation.HotelId, reservation.RoomId, command.Start, command.End, timeToConfirm),
                        () => events.GiveUpAsync(reservation.Id, earlier, cancellationToken),
                        cancellationToken))));
    }
}

public sealed class WithdrawPeriodChangeHandler(IAuthorizer authorizer, ReservationsDbContext db, IEventPublisher events)
    : ICommandHandler<WithdrawPeriodChange>
{
    public Task<Either<Exception, Unit>> HandleAsync(WithdrawPeriodChange command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.ReservationId, cancellationToken)
            .BindAsync(reservation => reservation.WithdrawProposal()
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(withdrawn => db.SaveReservationAsync(cancellationToken)
                    .BindAsync(_ => events.GiveUpAsync(reservation.Id, withdrawn, cancellationToken))));
}

public sealed class ConfirmReservationHandler(
    IAuthorizer authorizer, ReservationsDbContext db, ICommandDispatcher commands, IEventPublisher events)
    : ICommandHandler<ConfirmReservation>
{
    public Task<Either<Exception, Unit>> HandleAsync(ConfirmReservation command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.ReservationId, cancellationToken)
            .BindAsync(reservation => reservation.Confirm()
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(confirmation => db.SaveReservationAsync(cancellationToken)
                    .BindAsync(_ => events.GiveUpAsync(reservation.Id, confirmation.GivenUpHoldId, cancellationToken))
                    .BindAsync(_ => ConfirmClaimAsync(new ConfirmClaim(confirmation.HoldId), cancellationToken))));

    private async Task<Either<Exception, Unit>> ConfirmClaimAsync(ConfirmClaim ask, CancellationToken cancellationToken)
    {
        var answer = await commands.DispatchAsync(ask, cancellationToken);

        // Only a missing answer is worth a second call, with the same message, so that the inbox recognizes it. A module in the
        // same host always answers.
        var unanswered = answer.Match(Right: _ => false, Left: error => error is MessageReceiverUnavailableException);
        return unanswered ? await commands.DispatchAsync(ask, cancellationToken) : answer;
    }
}

public sealed class CancelReservationHandler(IAuthorizer authorizer, ReservationsDbContext db, IEventPublisher events)
    : ICommandHandler<CancelReservation>
{
    public Task<Either<Exception, Unit>> HandleAsync(CancelReservation command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.ReservationId, cancellationToken)
            .BindAsync(reservation => reservation.Cancel()
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ => db.SaveReservationAsync(cancellationToken))
                .BindAsync(_ => events.PublishChangeAsync(new ReservationCancelled(reservation.Id), cancellationToken)));
}

internal static class HoldingARoom
{
    // The cleanup has a time of its own: the one of the request may be over, which can be why it failed.
    private static readonly TimeSpan CleanupTime = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Holds the room, then runs <paramref name="then"/>. An error of either releases the hold, also when no answer says whether
    /// there is one, and the first error is returned. A release that fails changes nothing: the hold ends by itself.
    /// </summary>
    public static async Task<Either<Exception, Unit>> HoldAsync(
        this ICommandDispatcher commands, HoldRoom hold, Func<Task<Either<Exception, Unit>>> then, CancellationToken cancellationToken)
    {
        var result = await commands.DispatchAsync(hold, cancellationToken).BindAsync(_ => then());
        if (result.IsLeft)
        {
            using var cleanup = new CancellationTokenSource(CleanupTime);
            await commands.DispatchAsync(new ReleaseHold(hold.HoldId), cleanup.Token);
        }

        return result;
    }

    public static Task<Either<Exception, Unit>> GiveUpAsync(
        this IEventPublisher events, Guid reservationId, Option<Guid> holdId, CancellationToken cancellationToken) =>
        holdId.Match(
            Some: id => events.PublishChangeAsync(new PeriodGivenUp(reservationId, id), cancellationToken),
            None: () => UnitExt.DefaultEitherTask);
}

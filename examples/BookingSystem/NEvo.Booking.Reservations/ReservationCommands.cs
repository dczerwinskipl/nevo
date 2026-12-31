using System.Security.Cryptography;
using NEvo.Booking.Operations;
using NEvo.Transactions;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Outbox;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations;

// The days are whole, and the last one is free.

/// <summary>The caller chooses the id of the new reservation.</summary>
[RequirePermission<ManageReservations>]
public sealed record ReserveRoom(Guid ReservationId, Guid HotelId, Guid RoomId, DateOnly Start, DateOnly End, Guid OperationId) : Command, IUserOperation;

/// <summary>Proposes another period, which must have no day in common with the one the reservation holds.</summary>
[RequirePermission<ManageReservations>]
public sealed record ChangeReservationPeriod(Guid ReservationId, DateOnly Start, DateOnly End, Guid OperationId, string Version) : Command, IVersionedOperation;

[RequirePermission<ManageReservations>]
public sealed record WithdrawPeriodChange(Guid ReservationId, Guid OperationId, string Version) : Command, IVersionedOperation;

/// <summary>Confirms the reservation, or its changed period.</summary>
[RequirePermission<ManageReservations>]
public sealed record ConfirmReservation(Guid ReservationId, Guid OperationId, string Version) : Command, IVersionedOperation;

[RequirePermission<ManageReservations>]
public sealed record CancelReservation(Guid ReservationId, Guid OperationId, string Version) : Command, IVersionedOperation;

// Every handler saves before it sends or publishes: an own error or a lost race is found before anything happens in another module.

public sealed class ReserveRoomHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IOptions<ReservationOptions> options, TimeProvider clock, ICurrentIdentity caller, CurrentOperation operation)
    : ICommandHandler<ReserveRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ReserveRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        var id = new ReservationId(command.ReservationId);
        if (await db.Reservations.AnyAsync(reservation => reservation.Id == id, cancellationToken))
        {
            return Refusals.ReservationAlreadyMade.ToException();
        }

        var holdId = caller.HoldFor(command.OperationId);
        var timeToConfirm = options.Value.TimeToConfirm;
        return await Period.Create(command.Start, command.End)
            .Bind(period => Reservation.Reserve(
                id, new HotelId(command.HotelId), new RoomId(command.RoomId), period, holdId, timeToConfirm, clock.GetUtcNow()))
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(reservation => SaveAndHoldAsync(reservation, timeToConfirm, cancellationToken));
    }

    private async Task<Either<Exception, Unit>> SaveAndHoldAsync(
        Reservation reservation, TimeSpan timeToConfirm, CancellationToken cancellationToken)
    {
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync(cancellationToken);
        operation.Made(reservation.Version);

        // The other module is asked last.
        var hold = reservation.AskToHold(reservation.HoldId, reservation.Period, timeToConfirm);
        return await commands.DispatchAsync(hold, cancellationToken)
            .ReleaseOnFailureAsync(hold, commands);
    }
}

public sealed class ChangeReservationPeriodHandler(
    IAuthorizer authorizer, ReservationsDbContext db, ICommandDispatcher commands, IDomainEventDispatcher domainEvents,
    IOptions<ReservationOptions> options, TimeProvider clock, ICurrentIdentity caller, CurrentOperation operation)
    : ICommandHandler<ChangeReservationPeriod>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeReservationPeriod command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), command.Version, cancellationToken)
            .BindAsync(reservation => Period.Create(command.Start, command.End)
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(period => ProposeAsync(reservation, period, command.OperationId, cancellationToken)));

    private Task<Either<Exception, Unit>> ProposeAsync(Reservation reservation, Period period, Guid operationId, CancellationToken cancellationToken)
    {
        var holdId = caller.HoldFor(operationId);
        var timeToConfirm = options.Value.TimeToConfirm;
        var hold = reservation.AskToHold(holdId, period, timeToConfirm);

        return reservation.ProposePeriod(period, holdId, timeToConfirm, clock.GetUtcNow())
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(_ => db.SaveReservationAsync(reservation, operation, cancellationToken))
            .BindAsync(_ => HoldAndGiveUpEarlierAsync(hold, reservation, cancellationToken));
    }

    // The new period is held before an earlier proposal is given up. The other way round, a proposal that shares a day with the
    // earlier one would be accepted in one host and refused between services.
    private Task<Either<Exception, Unit>> HoldAndGiveUpEarlierAsync(
        HoldRoom hold, Reservation reservation, CancellationToken cancellationToken) =>
        commands.DispatchAsync(hold, cancellationToken)
            .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken))
            .ReleaseOnFailureAsync(hold, commands);
}

public sealed class WithdrawPeriodChangeHandler(IAuthorizer authorizer, ReservationsDbContext db, IDomainEventDispatcher domainEvents, CurrentOperation operation)
    : ICommandHandler<WithdrawPeriodChange>
{
    public Task<Either<Exception, Unit>> HandleAsync(WithdrawPeriodChange command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), command.Version, cancellationToken)
            .BindAsync(reservation => reservation.WithdrawProposal()
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveReservationAsync(reservation, operation, cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken)));
}

public sealed class ConfirmReservationHandler(
    IAuthorizer authorizer, ReservationsDbContext db, ICommandDispatcher commands, IDomainEventDispatcher domainEvents, CurrentOperation operation)
    : ICommandHandler<ConfirmReservation>
{
    public Task<Either<Exception, Unit>> HandleAsync(ConfirmReservation command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), command.Version, cancellationToken)
            .BindAsync(reservation => reservation.Confirm()
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveReservationAsync(reservation, operation, cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken))
                .BindAsync(_ => ConfirmClaimAsync(new ConfirmClaim(reservation.HoldId.Value), cancellationToken)));

    private async Task<Either<Exception, Unit>> ConfirmClaimAsync(ConfirmClaim ask, CancellationToken cancellationToken)
    {
        var answer = await commands.DispatchAsync(ask, cancellationToken);

        // Only a missing answer is worth a second call, with the same message, so that the inbox recognizes it. A module in the
        // same host always answers.
        var unanswered = answer.Match(Right: _ => false, Left: error => error is MessageReceiverUnavailableException);
        return (unanswered ? await commands.DispatchAsync(ask, cancellationToken) : answer)
            .MapLeft(HoldingARoom.AvailabilityError);
    }
}

public sealed class CancelReservationHandler(IAuthorizer authorizer, ReservationsDbContext db, IDomainEventDispatcher domainEvents, CurrentOperation operation)
    : ICommandHandler<CancelReservation>
{
    public Task<Either<Exception, Unit>> HandleAsync(CancelReservation command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), command.Version, cancellationToken)
            .BindAsync(reservation => reservation.Cancel()
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveReservationAsync(reservation, operation, cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken)));
}

internal static class HoldingARoom
{
    internal static Exception AvailabilityError(Exception error) =>
        error is MessageRefusedException { Code: ConcurrencyConflictException.Code }
            ? new ConcurrencyConflictException(innerException: error)
            : error;

    internal static HoldId HoldForCaller(string kind, string id, Guid operationId)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(kind);
        writer.Write(id);
        writer.Write(operationId.ToByteArray(bigEndian: true));
        return new HoldId(new Guid(SHA256.HashData(buffer.ToArray()).AsSpan(0, 16), bigEndian: true));
    }

    public static HoldId HoldFor(this ICurrentIdentity identity, Guid operationId)
    {
        var caller = identity.Identity.Effective!;
        return HoldForCaller(caller.Kind.ToString(), caller.Id, operationId);
    }

    // The cleanup has a time of its own: the one of the request may be over, which can be why it failed.
    private static readonly TimeSpan CleanupTime = TimeSpan.FromSeconds(5);

    /// <summary>What Availability is asked, so that nobody else gets the room in this period.</summary>
    public static HoldRoom AskToHold(this Reservation reservation, HoldId holdId, Period period, TimeSpan duration) => new(
        holdId.Value, reservation.Id.Value, reservation.HotelId.Value, reservation.RoomId.Value, period.Start, period.End, duration);

    /// <summary>
    /// Releases the hold when it, or what followed it, failed, also when no answer says whether there is one. The failure is
    /// returned unchanged. A release that fails changes nothing: the hold ends by itself.
    /// </summary>
    public static async Task<Either<Exception, Unit>> ReleaseOnFailureAsync(
        this Task<Either<Exception, Unit>> holding, HoldRoom hold, ICommandDispatcher commands)
    {
        var result = await holding;
        if (result.IsLeft)
        {
            using var cleanup = new CancellationTokenSource(CleanupTime);
            await commands.DispatchAsync(new ReleaseHold(hold.HoldId), cleanup.Token);
        }

        return result.MapLeft(AvailabilityError);
    }
}

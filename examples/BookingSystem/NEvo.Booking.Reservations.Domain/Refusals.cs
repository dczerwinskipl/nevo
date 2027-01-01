namespace NEvo.Booking.Reservations.Domain;

public static class Refusals
{
    public static Refusal ReservationAlreadyMade { get; } = new("reservation.already-made", "A reservation with this id is made already.");

    public static Refusal ReservationNotWaiting { get; } =
        new("reservation.not-waiting", "Only a reservation that waits for its confirmation, without proposed dates, is reserved again.");

    public static Refusal ReservationCancelled { get; } = new("reservation.cancelled", "A cancelled reservation cannot change.");

    public static Refusal PeriodNotInFuture { get; } = new("reservation.period-not-in-future", "A period starts in the future.");

    public static Refusal RoomNotAvailable { get; } = new("room.not-available", "The room is not available in this period.");

    public static Refusal InvalidPeriod { get; } = new("period.invalid", "A period ends after it starts.");
}

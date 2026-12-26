namespace NEvo.Booking.Reservations;

public sealed class ReservationOptions
{
    /// <summary>How long reception has to confirm a reservation or a changed period. The room is held for this long.</summary>
    public TimeSpan TimeToConfirm { get; set; } = TimeSpan.FromMinutes(15);
}

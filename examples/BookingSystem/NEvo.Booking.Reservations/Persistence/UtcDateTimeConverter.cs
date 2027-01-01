using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace NEvo.Booking.Reservations.Persistence;

/// <summary>Stores an instant as its UTC time, which every database compares. It is read back with the offset zero.</summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTimeOffset, DateTime>(
    moment => moment.UtcDateTime,
    stored => new DateTimeOffset(DateTime.SpecifyKind(stored, DateTimeKind.Utc)));

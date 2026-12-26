namespace NEvo.Booking.Availability.Domain;

/// <summary>A business refusal. The code is stable: callers and clients may rely on it.</summary>
public sealed record Refusal(string Code, string Message);

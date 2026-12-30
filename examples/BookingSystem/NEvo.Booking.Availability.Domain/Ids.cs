namespace NEvo.Booking.Availability.Domain;

/// <summary>The id of a room, as Availability knows it.</summary>
public readonly record struct RoomId(Guid Value) : ITypedId<RoomId, Guid>
{
    public static RoomId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}

/// <summary>The id of a hotel, as Availability knows it.</summary>
public readonly record struct HotelId(Guid Value) : ITypedId<HotelId, Guid>
{
    public static HotelId From(Guid value) => new(value);

    /// <summary>Only where the id is the scope of a permission.</summary>
    public static explicit operator Guid(HotelId id) => id.Value;

    public override string ToString() => Value.ToString();
}

/// <summary>The id of the claim of a reservation on a room that holds one period.</summary>
public readonly record struct HoldId(Guid Value) : ITypedId<HoldId, Guid>
{
    public static HoldId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}

/// <summary>The id of a reservation, as Availability knows it.</summary>
public readonly record struct ReservationId(Guid Value) : ITypedId<ReservationId, Guid>
{
    public static ReservationId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}

/// <summary>The id of maintenance, chosen by the caller.</summary>
public readonly record struct MaintenanceId(Guid Value) : ITypedId<MaintenanceId, Guid>
{
    public static MaintenanceId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}

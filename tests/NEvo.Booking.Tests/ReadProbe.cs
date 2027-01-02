using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NEvo.Booking.Tests;

/// <summary>Keeps the text of every query that a host sends to its database.</summary>
internal sealed class ReadProbe : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _reads = new();

    public void Clear() => _reads.Clear();

    /// <summary>The queries that return rows of reservations; the count of a list is not one.</summary>
    public IReadOnlyList<string> OfReservationRows() =>
        _reads.Where(text => text.Contains("\"Reservations\"") || text.Contains("[Reservations]"))
            .Where(text => !text.Contains("COUNT("))
            .ToList();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _reads.Enqueue(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

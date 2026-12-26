using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>Sends the commands of Availability as another module does: in process, without a user.</summary>
internal static class ModuleMessages
{
    public static HoldRoom AHold(Guid roomId, Days days, Guid? hotelId = null, Guid? holdId = null) => new(
        holdId ?? Guid.NewGuid(), Guid.NewGuid(), hotelId ?? Hotels.A, roomId, days.Start, days.End, TimeSpan.FromMinutes(15));

    /// <summary>"ok", the code of a refusal or of a lost race, or the name of the error.</summary>
    public static async Task<string> SendAsync(this MonolithSystem system, Command command)
    {
        await using var scope = system.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
        return result.Match(
            Right: _ => "ok",
            Left: error => error switch
            {
                MessageRefusedException refused => refused.Code,
                _ when ConcurrencyConflictException.Find(error) is not null => ConcurrencyConflictException.Code,
                _ => $"{error.GetType().Name}: {error.Message}"
            });
    }
}

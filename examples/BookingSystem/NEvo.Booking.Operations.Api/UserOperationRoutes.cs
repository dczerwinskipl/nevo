using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Booking.Operations;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;

namespace Microsoft.AspNetCore.Routing;

public static class UserOperationRoutes
{
    public static RouteHandlerBuilder MapUserOperation<T, TContext>(
        this IEndpointRouteBuilder endpoints, string path,
        Func<IServiceProvider, T, CancellationToken,
            Task<(Guid? Hotel, Func<Guid, CancellationToken, Task<bool>> Allowed)>> findHotel)
        where T : Command, IUserOperation where TContext : DbContext =>
        endpoints.MapPost(path, async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var command = await http.Request.ReadFromJsonAsync<T>(ct);
                if (command is null || command.OperationId.Version != 7 ||
                    (command.OperationId.ToByteArray()[8] & 192) != 128 ||
                    Convert.ToInt64(command.OperationId.ToString("N")[..12], 16) > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
                    command is IVersionedOperation change && !Guid.TryParseExact(change.Version, "N", out _))
                    return Problem(400, "operation.malformed");

                var services = http.RequestServices;
                var (hotel, allowed) = await findHotel(services, command, ct);
                var runner = services.GetRequiredService<OperationRunner<TContext>>();
                return Results.Ok(await runner.RunAsync(command, hotel, allowed, ct));
            }
            catch (ArgumentOutOfRangeException error) when (error.ParamName == nameof(IUserOperation.OperationId))
            {
                return Problem(400, "operation.malformed");
            }
            catch (JsonException)
            {
                return Problem(400, "operation.malformed");
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ResourceNotFoundException)
            {
                return Problem(404, "not-found");
            }
            catch (MessageRefusedException refusal)
            {
                return Problem(409, refusal.Code, refusal.Message);
            }
            catch (Exception error) when (ConcurrencyConflictException.Find(error) is not null ||
                error is DbUpdateConcurrencyException or TimeoutException)
            {
                return Problem(503, "operation.try-again");
            }
            catch (Exception error)
            {
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(T)).LogError(error, "User operation failed.");
                return Results.Problem(statusCode: 500);
            }
        }).Accepts<T>("application/json").RequireAuthorization();

    private static IResult Problem(int status, string code, string? detail = null) =>
        Results.Problem(statusCode: status, detail: detail ?? code, extensions: new Dictionary<string, object?>
        {
            ["nevoCode"] = code, ["nevoOutcome"] = status == 409 ? "refused" : "failed"
        });
}

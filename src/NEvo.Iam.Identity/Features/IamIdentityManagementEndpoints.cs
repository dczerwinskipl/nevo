using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using NEvo.Iam.Identity.Accounts;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Transactions;

namespace NEvo.Iam.Identity.Features;

/// <summary>
/// The HTTP form of the management commands and queries. Every endpoint requires authentication and dispatches through NEvo
/// messaging, so a denial reaches the pipeline and is audited. Statuses follow <c>NEvo.Messaging.Web</c>: 409 for a concurrency conflict, 403, 404, otherwise 500.
/// </summary>
internal static class IamIdentityManagementEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints, string prefix)
    {
        var group = endpoints.MapGroup(prefix);
        group.RequireAuthorization();

        Command<CreateAccount>(group, "/accounts");
        Command<DeactivateAccount>(group, "/accounts/deactivate");
        Command<ReactivateAccount>(group, "/accounts/reactivate");
        Command<DeleteAccount>(group, "/accounts/delete");
        Command<ResetAccountPassword>(group, "/accounts/reset-password");
        Command<ResetAccountMfa>(group, "/accounts/reset-mfa");
        Command<RevokeAccountSessions>(group, "/accounts/revoke-sessions");
        Command<ChangeClientRedirectUris>(group, "/clients/redirect-uris");
        Command<DeleteClient>(group, "/clients/delete");

        group.MapGet("/me", ([FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
            => Dispatch(queries, new GetOwnProfile(), cancellationToken));
        group.MapGet("/accounts", (int? skip, int? take, [FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
            => Dispatch(queries, new ListAccounts(skip ?? 0, take ?? 100), cancellationToken));
        // Ids are in the query string or the body: they may contain '/'.
        group.MapGet("/accounts/details", (string accountId, [FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
            => Dispatch(queries, new GetAccount(accountId), cancellationToken));
        group.MapGet("/clients", (int? skip, int? take, [FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
            => Dispatch(queries, new ListClients(skip ?? 0, take ?? 100), cancellationToken));

        // Generated secrets and codes are in this one response only.
        group.MapPost("/accounts/mfa-enrollment-code", async (
            MfaEnrollmentCodeRequest request, [FromServices] ICommandDispatcher commands, [FromServices] IOptions<IamIdentityOptions> options,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            var code = IamEnrollmentCodes.NewCode();
            var result = await commands.DispatchAsync(new IssueMfaEnrollmentCode(request.AccountId, code), cancellationToken);
            return NotStored(context, result, () => new MfaEnrollmentCodeResponse(
                request.AccountId, code, (int)options.Value.MfaEnrollmentCodeLifetime.TotalSeconds));
        });
        group.MapPost("/clients", async (RegisterClientRequest request, [FromServices] ICommandDispatcher commands, HttpContext context, CancellationToken cancellationToken) =>
        {
            var secret = request.Confidential ? NewSecret() : null;
            var result = await commands.DispatchAsync(new RegisterClient(
                request.ClientId, request.DisplayName, secret, request.GrantTypes, request.RedirectUris,
                request.PostLogoutRedirectUris, request.Scopes), cancellationToken);
            return Secret(context, result, request.ClientId, secret);
        });
        group.MapPost("/clients/rotate-secret", async (RotateClientSecretRequest request, [FromServices] ICommandDispatcher commands, HttpContext context, CancellationToken cancellationToken) =>
        {
            var secret = NewSecret();
            var result = await commands.DispatchAsync(new RotateClientSecret(request.ClientId, secret), cancellationToken);
            return Secret(context, result, request.ClientId, secret);
        });
    }

    private static void Command<TCommand>(IEndpointRouteBuilder group, string route) where TCommand : Command
        => group.MapPost(route, async (TCommand command, [FromServices] ICommandDispatcher commands, CancellationToken cancellationToken)
            => Result(await commands.DispatchAsync(command, cancellationToken), _ => Results.Ok()));

    private static async Task<IResult> Dispatch<TResult>(IQueryDispatcher queries, Query<TResult> query, CancellationToken cancellationToken)
        => Result(await queries.DispatchAsync(query, cancellationToken), value => Results.Ok(value));

    private static IResult Secret(HttpContext context, Either<Exception, Unit> result, string clientId, string? secret)
        => NotStored(context, result, () => new ClientSecretResponse(clientId, secret));

    /// <summary>A response with a credential: no cache keeps it.</summary>
    private static IResult NotStored<TResponse>(HttpContext context, Either<Exception, Unit> result, Func<TResponse> response)
        => Result(result, _ =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(response());
        });

    private static IResult Result<T>(Either<Exception, T> result, Func<T, IResult> success)
        => result.Match(
            Right: success,
            Left: exception => ConcurrencyConflictException.Find(exception) is { } conflict
                ? Results.Problem(
                    detail: conflict.Message,
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?>
                    {
                        ["nevoOutcome"] = "refused",
                        ["nevoCode"] = ConcurrencyConflictException.Code
                    })
                : Results.Problem(detail: exception.Message, statusCode: exception switch
                {
                    UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                    ResourceNotFoundException => StatusCodes.Status404NotFound,
                    _ => StatusCodes.Status500InternalServerError
                }));

    private static string NewSecret()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record RegisterClientRequest(
        string ClientId, string DisplayName, bool Confidential, IReadOnlyList<string> GrantTypes, IReadOnlyList<string>? RedirectUris,
        IReadOnlyList<string>? PostLogoutRedirectUris, IReadOnlyList<string>? Scopes);

    private sealed record RotateClientSecretRequest(string ClientId);

    private sealed record MfaEnrollmentCodeRequest(string AccountId);

    private sealed record ClientSecretResponse(string ClientId, string? ClientSecret);
}

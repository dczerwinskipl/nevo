using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Http;
using NEvo.Messaging.Context;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Messaging.Web;

public static class HttpResults
{
    /// <summary>200 with the value; a refusal 409, "not found" 404, no right 403, a malformed message 400; everything else 500.</summary>
    public static IResult ToHttpResult<TResult>(this Either<Exception, TResult> result)
        => result.Match(
            Right: value => Results.Ok(value),
            Left: ex => ToProblem(ex)
        );

    // Shared Right→200/Left→Problem mapping for the command and query endpoints, and for custom endpoints; /dispatch builds on
    // it. An exhausted race or database timeout on a repeatable operation is 503 operation.try-again (checked before
    // ConcurrencyConflictException.Find because it wraps the conflict). A concurrency conflict, also inside a wrapper, is 409
    // (ConcurrencyConflictException.Find). Otherwise it matches on MalformedMessageException (400), the BCL
    // UnauthorizedAccessException (403) and NEvo.Messaging's MessageRefusedException (409) and ResourceNotFoundException (404),
    // not on NEvo.Messaging.Authorization's derived types — this file has, and gains, no project reference to that package.
    // Everything else, including KeyNotFoundException, stays a 500.
    internal static IResult ToProblem(Exception exception, string otherOutcome = Failed)
        => exception is OperationTryAgainException tryAgain
            ? Problem(tryAgain, StatusCodes.Status503ServiceUnavailable, "unavailable", OperationTryAgainException.Code)
            : ConcurrencyConflictException.Find(exception) is { } conflict
                ? Problem(conflict, StatusCodes.Status409Conflict, "refused", ConcurrencyConflictException.Code)
                : exception switch
                {
                    MalformedMessageException malformed => Problem(malformed, StatusCodes.Status400BadRequest, "malformed", malformed.Code),
                    MessageRefusedException refused => Problem(exception, StatusCodes.Status409Conflict, "refused", refused.Code),
                    UnauthorizedAccessException => Problem(exception, StatusCodes.Status403Forbidden, "forbidden"),
                    ResourceNotFoundException => Problem(exception, StatusCodes.Status404NotFound, "not-found"),
                    _ => Problem(exception, StatusCodes.Status500InternalServerError, otherOutcome)
                };

    internal const string Failed = "failed";

    internal static IResult Problem(Exception exception, int statusCode, string outcome, string? code = null)
    {
        var members = new Dictionary<string, object?> { ["nevoOutcome"] = outcome };
        if (code is not null)
        {
            members["nevoCode"] = code;
        }

        return Results.Problem(detail: Detail(exception.Message), statusCode: statusCode, extensions: members);
    }

    // A caller keeps the first 32 KB of an answer, and nevoOutcome comes after the detail. So a longer message is cut.
    private static string Detail(string message)
    {
        const int maxBytes = 24 * 1024;
        if (JsonSerializer.SerializeToUtf8Bytes(message).Length <= maxBytes)
        {
            return message;
        }

        // A character takes at most six bytes of JSON.
        var length = maxBytes / 6;
        return message[..(char.IsHighSurrogate(message[length - 1]) ? length - 1 : length)];
    }
}

using System.Net;
using System.Text.Json;
using NEvo.Messaging.Context;
using NEvo.Messaging.Outbox;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web;

/// <summary>
/// What a caller of another host makes of a call without a success status: the one place for these rules. What happened decides,
/// not the type of the exception, because a handler of the HTTP client can throw types that are not known here.
/// </summary>
internal static class ReceiverAnswers
{
    /// <param name="receiver">Name of the receiver, which is the name of its HTTP client.</param>
    /// <param name="error">The error of sending: a <see cref="HttpResponseException"/> when there is a response.</param>
    /// <param name="cancellationToken">The token of the caller.</param>
    public static Exception Read(string receiver, Exception error, CancellationToken cancellationToken)
    {
        // Before HttpRequestException, which it derives from.
        if (error is HttpResponseException response)
        {
            return ReadResponse(receiver, response);
        }

        // Only the caller's own cancellation: a time limit of the HTTP client is an OperationCanceledException too.
        if (cancellationToken.IsCancellationRequested)
        {
            return error as OperationCanceledException
                ?? new OperationCanceledException("The call was cancelled.", error, cancellationToken);
        }

        // Also the error of a token that could not be obtained. A wrong "reached" only costs calls, a wrong "not reached"
        // would pause the receiver.
        return new MessageReceiverUnavailableException(receiver, reached: error is not HttpRequestException, error);
    }

    /// <summary>The problem <c>detail</c> of an answer, when its body has one.</summary>
    public static string? ReadDetail(HttpResponseException response) => ReadProblem(response.Body).Detail;

    private static Exception ReadResponse(string receiver, HttpResponseException response)
    {
        var (outcome, code, detail) = ReadProblem(response.Body);
        return outcome switch
        {
            "refused" when !string.IsNullOrEmpty(code) => new MessageRefusedException(code, detail ?? string.Empty),
            "not-found" => new ResourceNotFoundException(detail ?? string.Empty),
            "unavailable" => new MessageReceiverUnavailableException(receiver, reached: true, response),
            null => ReadStatus(receiver, response),
            _ => response
        };
    }

    // Without nevoOutcome the answer did not come from a NEvo handler, so it is never a refusal or "not found".
    private static Exception ReadStatus(string receiver, HttpResponseException response)
        => response.StatusCode switch
        {
            >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound
                or HttpStatusCode.MethodNotAllowed
                or HttpStatusCode.RequestTimeout
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout => new MessageReceiverUnavailableException(receiver, reached: false, response),
            >= HttpStatusCode.InternalServerError => new MessageReceiverUnavailableException(receiver, reached: true, response),
            _ => response
        };

    private static (string? Outcome, string? Code, string? Detail) ReadProblem(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return default;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                ? (Text(root, "nevoOutcome"), Text(root, "nevoCode"), Text(root, "detail"))
                : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string? Text(JsonElement problem, string name)
        => problem.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

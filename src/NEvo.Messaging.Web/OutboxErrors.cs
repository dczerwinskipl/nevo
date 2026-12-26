using NEvo.Messaging.Outbox;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web;

/// <summary>
/// Adds the problem <c>detail</c> of the receiver to the message of an error, so that <c>LastError</c> of the outbox says why it
/// failed. Only for the outbox: a command endpoint would show the text of another service to its user.
/// </summary>
internal static class OutboxErrors
{
    private const int DetailLimit = 1000;

    /// <summary>The same error for the outbox: what is counted or deferred stays counted or deferred.</summary>
    public static Exception WithDetail(Exception error) => error switch
    {
        HttpResponseException response => Detailed(response),
        MessageReceiverUnavailableException { InnerException: HttpResponseException response } unavailable
            => new MessageReceiverUnavailableException(unavailable.Receiver, unavailable.Reached, Detailed(response)),
        _ => error
    };

    private static HttpResponseException Detailed(HttpResponseException response)
    {
        var detail = ReceiverAnswers.ReadDetail(response);
        if (string.IsNullOrWhiteSpace(detail) || response.StatusCode is not { } status)
        {
            return response;
        }

        // Not between the two halves of one character.
        var length = Math.Min(detail.Length, DetailLimit);
        if (length < detail.Length && char.IsHighSurrogate(detail[length - 1]))
        {
            length--;
        }

        return new DetailedHttpResponseException(status, response.Body, detail[..length]);
    }

    private sealed class DetailedHttpResponseException(System.Net.HttpStatusCode status, string? body, string detail)
        : HttpResponseException(status, body)
    {
        public override string Message => $"{base.Message}. {detail}";
    }
}

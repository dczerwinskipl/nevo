using System.Net;
using NEvo.Messaging.Context;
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

        // Their message is the detail itself.
        MessageRefusedException refused when refused.Message.Length > DetailLimit
            => new MessageRefusedException(refused.Code, Cut(refused.Message)),
        ResourceNotFoundException notFound when notFound.Message.Length > DetailLimit
            => new ResourceNotFoundException(Cut(notFound.Message)),
        _ => error
    };

    private static HttpResponseException Detailed(HttpResponseException response)
    {
        var detail = ReceiverAnswers.ReadDetail(response);
        return string.IsNullOrWhiteSpace(detail) || response.StatusCode is not { } status
            ? response
            : new WithReason.HttpResponseException(status, response.Body, Cut(detail));
    }

    private static string Cut(string detail)
    {
        // Not between the two halves of one character.
        var length = Math.Min(detail.Length, DetailLimit);
        if (length < detail.Length && char.IsHighSurrogate(detail[length - 1]))
        {
            length--;
        }

        return detail[..length];
    }

    // The worker writes the name of the type into LastError, so it stays the name that operators know.
    private static class WithReason
    {
        public sealed class HttpResponseException(HttpStatusCode status, string? body, string detail)
            : NEvo.Web.Client.HttpResponseException(status, body)
        {
            public override string Message => $"{base.Message}. {detail}";
        }
    }
}

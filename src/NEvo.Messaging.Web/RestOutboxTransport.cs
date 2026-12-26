using LanguageExt;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web;

/// <summary>
/// Sends stored events to <c>/dispatch</c> of one receiver with the client of messages, so an answer is read as for a command.
/// The receiver is the HTTP client of the same name.
/// </summary>
internal sealed class RestOutboxTransport(
    string receiver,
    IHttpClientServiceFactory httpClientFactory,
    IOptionsMonitor<HttpClientServiceConfiguration> clientOptions) : IOutboxTransport
{
    public string Receiver => receiver;

    public async Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken)
    {
        var sent = await new RestMessageClientService(httpClientFactory, Options.Create(clientOptions.Get(receiver)))
            .DispatchAsync(message, cancellationToken);

        return sent.MapLeft(OutboxErrors.WithDetail);
    }
}

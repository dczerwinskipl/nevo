using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LanguageExt;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Transporting;
using NEvo.Web.Client;
using NEvo.Web.Client.Rest;

namespace NEvo.Messaging.Web;

public class RestMessageClientService : RestClientServiceBase, IRestMessageClientService
{
    public RestMessageClientService(IHttpClientServiceFactory httpClientFactory, IOptions<HttpClientServiceConfiguration> options) : base(httpClientFactory, options)
    {
    }

    // Any success status means the message was handled, whatever the body is.
    public Task<Either<Exception, Unit>> DispatchAsync(MessageEnvelopeDto messageEnvelopeDto, CancellationToken cancellationToken)
        => SendMessageAsync(messageEnvelopeDto, cancellationToken).MapAsync(response =>
        {
            response.Dispose();
            return Unit.Default;
        });

    public Task<Either<Exception, TResult>> DispatchAsync<TResult>(MessageEnvelopeDto messageEnvelopeDto, CancellationToken cancellationToken)
        => SendMessageAsync(messageEnvelopeDto, cancellationToken).BindAsync(response => ReadResultAsync<TResult>(response, cancellationToken));

    // Web JSON, as /dispatch writes it: read with other options, the values arrive empty and without an error.
    private static async Task<Either<Exception, TResult>> ReadResultAsync<TResult>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using (response)
            {
                var result = await response.Content.ReadFromJsonAsync<TResult>(JsonSerializerOptions.Web, cancellationToken);

                // null is not a result, in process either.
                return result is null
                    ? new InvalidOperationException("The receiver answered null instead of a result.")
                    : result;
            }
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    // Not PostAsync: the rules for a missing answer are for errors of sending, not for errors of reading a result.
    private async Task<Either<Exception, HttpResponseMessage>> SendMessageAsync(MessageEnvelopeDto messageEnvelopeDto, CancellationToken cancellationToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "dispatch")
            {
                Content = new StringContent(JsonSerializer.Serialize(messageEnvelopeDto), Encoding.UTF8, "application/json")
            };

            var sent = await SendAsync(request, cancellationToken);
            var receiver = string.IsNullOrEmpty(_httpClientConfiguration.Name) ? "(unnamed)" : _httpClientConfiguration.Name;
            return sent.MapLeft(error => ReceiverAnswers.Read(receiver, error, cancellationToken));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

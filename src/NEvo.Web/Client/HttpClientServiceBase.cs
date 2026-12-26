using LanguageExt;
using Microsoft.Extensions.Options;
using System.Text;

namespace NEvo.Web.Client;

public abstract class HttpClientServiceBase(IHttpClientServiceFactory httpClientFactory, IOptions<HttpClientServiceConfiguration> options)
{
    private const int MaxErrorBodyBytes = 32 * 1024;

    protected HttpClientServiceConfiguration _httpClientConfiguration = options.Value;

    protected Task<Either<Exception, HttpResponseMessage>> SendAsync(HttpRequestMessage request)
        => SendAsync(request, default);

    /// <remarks>
    /// A response without a success status is a <see cref="HttpResponseException"/>. An error while the client is created or
    /// authenticated, so before the request is sent, is a <see cref="HttpRequestException"/> without a status, with that error
    /// inside: an answer of a token endpoint is not an answer of the called service. A cancelled call returns an
    /// <see cref="OperationCanceledException"/>. Getting a token is not cancelled.
    /// </remarks>
    protected async Task<Either<Exception, HttpResponseMessage>> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new OperationCanceledException(cancellationToken);
        }

        Either<Exception, HttpClient> client;
        try
        {
            client = await httpClientFactory.CreateClientAsync(_httpClientConfiguration.Name);
        }
        catch (Exception exception)
        {
            client = exception;
        }

        return await client
            .MapLeft(error => NotSent(error, cancellationToken))
            .BindAsync(httpClient => SendAsync(httpClient, request, cancellationToken));
    }

    private static Exception NotSent(Exception error, CancellationToken cancellationToken)
        => cancellationToken.IsCancellationRequested
            ? new OperationCanceledException("The call was cancelled.", error, cancellationToken)
            : new HttpRequestException($"The request was not sent, the HTTP client could not be prepared: {error.Message}", error);

    private static async Task<Either<Exception, HttpResponseMessage>> SendAsync(HttpClient httpClient, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                return new HttpResponseException(response.StatusCode, await ReadErrorBodyAsync(response, cancellationToken));
            }
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    // The status is the answer: a body that cannot be read does not replace it.
    private static async Task<string?> ReadErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var bytes = new byte[MaxErrorBodyBytes];
            var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);

            // Without a flush a character that the limit cuts in two is left out.
            var chars = new char[Encoding.UTF8.GetMaxCharCount(length)];
            var count = Encoding.UTF8.GetDecoder().GetChars(bytes, 0, length, chars, 0, flush: false);
            return new string(chars, 0, count);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

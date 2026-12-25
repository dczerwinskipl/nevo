using System.Net;

namespace NEvo.Web.Client;

/// <summary>A response without a success status, with the status and the body.</summary>
/// <param name="statusCode">Status of the response, also in <see cref="HttpRequestException.StatusCode"/>.</param>
/// <param name="body">Body of the response. <see cref="HttpClientServiceBase"/> keeps at most its first 32 KB.</param>
public class HttpResponseException(HttpStatusCode statusCode, string? body)
    : HttpRequestException($"Server returned error code: {statusCode}", null, statusCode)
{
    public string? Body { get; } = body;
}

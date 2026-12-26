using LanguageExt;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NEvo.Web.Client;

public record OAuthAuthenticationConfiugration(string TokenEndpoint = "", string ClientId = "", string ClientSecret = "");

/// <summary>Authenticates a client with a token of the client-credentials grant.</summary>
/// <remarks>
/// An instance keeps its token until one minute before it expires, but at least for half of its lifetime (<c>expires_in</c>).
/// An answer without a positive <c>expires_in</c> is not kept, and neither is a failed request. Callers that need a token at the
/// same moment share one request and its result, also an error.
/// </remarks>
public class OAuthAuthenticationStrategy : HttpClientServiceBase, IAuthenticationStrategy
{
    private static readonly TimeSpan RenewalMargin = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private KeptToken? _kept;
    private Task<Either<Exception, string>>? _request;

    private readonly string _tokenEndpoint;
    private readonly string _clientId;
    private readonly string _clientSecret;

    public OAuthAuthenticationStrategy(IHttpClientServiceFactory httpClientFactory, IOptions<HttpClientServiceConfiguration> options, IOptions<OAuthAuthenticationConfiugration> authOptions)
        : this(httpClientFactory, options, authOptions.Value.TokenEndpoint, authOptions.Value.ClientId, authOptions.Value.ClientSecret)
    {

    }

    public OAuthAuthenticationStrategy(IHttpClientServiceFactory httpClientFactory, IOptions<HttpClientServiceConfiguration> options, string tokenEndpoint, string clientId, string clientSecret) : base(httpClientFactory, options)
    {
        _tokenEndpoint = tokenEndpoint;
        _clientId = clientId;
        _clientSecret = clientSecret;
    }

    public async Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client)
        => await GetTokenAsync().MapAsync(token =>
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        });

    /// <summary>The clock that says how old a kept token is.</summary>
    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    private Task<Either<Exception, string>> GetTokenAsync()
    {
        TaskCompletionSource<Either<Exception, string>> request;
        lock (_gate)
        {
            if (_kept is { } kept && TimeProvider.GetElapsedTime(kept.RequestedAt) < kept.KeepFor)
            {
                return Task.FromResult<Either<Exception, string>>(kept.Token);
            }

            if (_request is not null)
            {
                return _request;
            }

            request = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _request = request.Task;
        }

        // Outside the lock: creating the client runs code of the application.
        _ = CompleteAsync(request);
        return request.Task;
    }

    private async Task CompleteAsync(TaskCompletionSource<Either<Exception, string>> request)
    {
        // The lifetime counts from before the request, so the token is never taken for younger than it is.
        var requestedAt = TimeProvider.GetTimestamp();
        Either<Exception, string> result;
        KeptToken? kept = null;
        try
        {
            result = (await RequestTokenAsync()).Map(token =>
            {
                kept = token.KeepFor is { } keepFor ? new(token.Value, requestedAt, keepFor) : null;
                return token.Value;
            });
        }
        catch (Exception exception)
        {
            result = exception;
        }

        lock (_gate)
        {
            _kept = kept;
            _request = null;
        }

        request.SetResult(result);
    }

    private async Task<Either<Exception, ReceivedToken>> RequestTokenAsync()
    {
        // TODO: extend cases
        var requestContent = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("grant_type", "client_credentials"),
            new KeyValuePair<string, string>("client_id", _clientId),
            new KeyValuePair<string, string>("client_secret", _clientSecret),
        ]);

        var request = new HttpRequestMessage(HttpMethod.Post, _tokenEndpoint)
        {
            Content = requestContent
        };

        return await SendAsync(request).BindAsync(ParseResponse);
    }

    private async Task<Either<Exception, ReceivedToken>> ParseResponse(HttpResponseMessage response)
    {
        try
        {
            var responseContent = await response.Content.ReadAsStringAsync();
            var tokenResponse = JsonSerializer.Deserialize<OAuthTokenResponse>(responseContent);
            if (string.IsNullOrEmpty(tokenResponse?.AccessToken))
            {
                return new InvalidOperationException("Token was null or empty.");
            }

            return new ReceivedToken(tokenResponse.AccessToken, KeepFor(responseContent));
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    // Null when the answer does not say how long the token is valid. Some servers write the number as a string.
    private static TimeSpan? KeepFor(string responseContent)
    {
        using var document = JsonDocument.Parse(responseContent);
        if (!document.RootElement.TryGetProperty("expires_in", out var expiresIn))
        {
            return null;
        }

        var seconds = expiresIn.ValueKind switch
        {
            JsonValueKind.Number when expiresIn.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(expiresIn.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var text) => text,
            _ => 0
        };
        if (seconds <= 0)
        {
            return null;
        }

        var lifetime = TimeSpan.FromSeconds(seconds);
        var beforeTheEnd = lifetime - RenewalMargin;
        return beforeTheEnd > lifetime / 2 ? beforeTheEnd : lifetime / 2;
    }

    private sealed record ReceivedToken(string Value, TimeSpan? KeepFor);

    private sealed record KeptToken(string Token, long RequestedAt, TimeSpan KeepFor);
}

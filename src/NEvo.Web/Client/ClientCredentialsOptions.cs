using LanguageExt;

namespace NEvo.Web.Client;

public sealed class ClientCredentialsOptions
{
    /// <summary>The name of the HTTP client that asks for the token, for example to give it a timeout.</summary>
    public const string HttpClientName = "NEvo.ClientCredentials";
    public string TokenEndpoint { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

internal sealed record ClientCredentialsStrategyKey(string Client);

internal sealed class TokenHttpClientServiceFactory(IHttpClientFactory httpClientFactory) : IHttpClientServiceFactory
{
    public Task<Either<Exception, HttpClient>> CreateClientAsync(string name)
        => Task.FromResult<Either<Exception, HttpClient>>(httpClientFactory.CreateClient(name));
}

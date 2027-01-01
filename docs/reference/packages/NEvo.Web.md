---
id: packages.nevo-web
type: reference
title: NEvo.Web
status: current
dependencies:
  - NEvo.Core
summary: >
  HTTP client wrapper: named/configured HttpClient instances with pluggable
  authentication (OAuth client-credentials or none) and a REST client base. Not ASP.NET
  Core middleware or routing, despite the name.
read_when:
  - inspecting NEvo.Web outbound HTTP client and auth strategies
---

# NEvo.Web

## Purpose

`NEvo.Web` (namespace `NEvo.Web.Client`) wraps `IHttpClientFactory` with named,
configured client instances, pluggable authentication, and a REST convenience base
class. It is an **outbound HTTP client library**, not ASP.NET Core middleware or
routing — every real source file is under `Client/`.

## When to use

Whenever a service needs to make outbound HTTP calls with named/configured clients,
optionally with OAuth client-credentials authentication.

## When not to use

For inbound HTTP (exposing your own endpoints), this package is not relevant — see
[`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) for message/command endpoint mapping, or
plain ASP.NET Core routing for anything outside NEvo's messaging pipeline.

## Responsibilities

- Register and configure named `HttpClient` instances (`AddHttpClientServices`,
  `HttpClientServiceConfiguration`).
- Authenticate outbound requests via a pluggable strategy
  (`IAuthenticationStrategy`: `NoAuthenticationStrategy` or
  `OAuthAuthenticationStrategy`, client-credentials flow).
- Provide a base class for typed HTTP clients (`HttpClientServiceBase`) and a REST
  convenience layer on top (`RestClientServiceBase`: `GetAsync`/`PostAsync` with JSON
  (de)serialization).

## Dependencies

Depends only on `NEvo.Core` — see `src/NEvo.Web/NEvo.Web.csproj`'s single
`ProjectReference`.

## Public surface

Grounded directly in `src/NEvo.Web/Client/**/*.cs`.

```csharp
public interface IHttpClientServiceFactory
{
    Task<Either<Exception, HttpClient>> CreateClientAsync(string name);
}

public interface IAuthenticationStrategy
{
    Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client);
}

public abstract class HttpClientServiceBase(IHttpClientServiceFactory httpClientFactory, IOptions<HttpClientServiceConfiguration> options)
{
    protected Task<Either<Exception, HttpResponseMessage>> SendAsync(HttpRequestMessage request);
    protected Task<Either<Exception, HttpResponseMessage>> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}

public class HttpResponseException(HttpStatusCode statusCode, string? body) : HttpRequestException
{
    public string? Body { get; }
}

public abstract class RestClientServiceBase : HttpClientServiceBase
{
    protected Task<Either<Exception, TResponse>> GetAsync<TResponse>(string url, IDictionary<string, string>? queryParams = null);
    protected Task<Either<Exception, TResponse>> PostAsync<TResponse>(string url, IDictionary<string, string>? queryParams = null);
    protected Task<Either<Exception, TResponse>> PostAsync<TRequest, TResponse>(string url, TRequest requestData, IDictionary<string, string>? queryParams = null);
    // Each of the three also has an overload that takes queryParams and then a CancellationToken, both required.
}
public sealed class ClientCredentialsOptions
{
    public const string HttpClientName = "NEvo.ClientCredentials";
    public string TokenEndpoint { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

// Microsoft.Extensions.DependencyInjection.ServiceCollectionExtensions
public static IServiceCollection AddClientCredentials(this IServiceCollection services, string client, Action<ClientCredentialsOptions> configure);
```

`HttpClientServiceBase.SendAsync` wraps `HttpClient.SendAsync`, so a caller never needs a `try`/`catch` around
it, per NEvo's `Either<Exception, T>` convention (see [`NEvo.Core.md`](NEvo.Core.md)):

| What happened | `Left` |
|---|---|
| A response without a success status | `HttpResponseException`, which is an `HttpRequestException`, with `StatusCode` and the first 32 KB of the body, read as UTF-8 |
| The client could not be created or authenticated, so nothing was sent | `HttpRequestException` without a status, with the former error inside. This keeps an answer of a token endpoint apart from an answer of the called service |
| The caller cancelled | `OperationCanceledException` |
| Anything else that was thrown while sending, for example a connection error or a time limit | That exception |

**Cancellation.** The overloads without a `CancellationToken` pass `default`. Getting a token cannot be cancelled:
`IAuthenticationStrategy` and `IHttpClientServiceFactory` take no token. Give the client of a token endpoint a time limit of its
own (`HttpClient.Timeout`), because the limit of the client that sends the request does not cover it.

**Changes for existing applications.** An error while getting a token, also "Token was null or empty", now arrives as
`HttpRequestException` with the former error inside. A response without a success status is now a `HttpResponseException`
with its `StatusCode` set; code that checks for exactly `HttpRequestException`, or for a missing status, has to change.

## Configuration

```csharp
builder.Services.AddHttpClient(ClientCredentialsOptions.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(2));
builder.Services.AddHttpClientService<IMyApiClient, MyApiClient>(opts =>
{
    opts.Name = "my-api";
    opts.BaseAddress = new Uri("https://api.example.com");
});
builder.Services.AddClientCredentials("my-api", options =>
{
    options.TokenEndpoint = "https://identity.example.com/connect/token";
    options.ClientId = "my-service";
    options.ClientSecret = secret;
});
```

`AddHttpClientService<TService, TClient>` registers the named `HttpClient` (via
`IHttpClientFactory`), the `HttpClientServiceConfiguration` (as named options), and
`TService` → `TClient` (constructed via `ActivatorUtilities`, so `TClient` can take
additional DI-resolved constructor parameters beyond the required
`IHttpClientServiceFactory`/`IOptions<HttpClientServiceConfiguration>`). The simpler
`AddHttpClientService<TService, TClient>(name, baseAddress)` overload defaults to
`NoAuthenticationStrategy`.

`AddClientCredentials(client, configure)` attaches an `OAuthAuthenticationStrategy` to
the named client `client` without circular options dependencies. Token requests use the
named HTTP client `ClientCredentialsOptions.HttpClientName` (`"NEvo.ClientCredentials"`),
so the host can configure its timeout or message handlers independently. Setting a manual
`AuthenticationStrategy` directly on `HttpClientServiceConfiguration` remains supported
and is preserved.

`OAuthAuthenticationStrategy` fetches a bearer token via the OAuth2 client-credentials
grant (`grant_type=client_credentials`) against a configured token endpoint, then sets
it as the outbound `Authorization` header. It is itself an `HttpClientServiceBase`
subclass — token-fetching goes through the same `SendAsync`/error-wrapping as any other
request. It only supports the client-credentials grant — no authorization-code or
refresh-token support.

**Kept tokens.** An instance keeps its token and uses it for later calls:

- It asks for a new one from one minute before the token expires (`expires_in`), but never earlier than after half of its
  lifetime.
- An answer without a positive `expires_in` is not kept.
- Callers that need a token at the same moment share one request and its result, also an error. A failed request is not
  kept, so the next call asks again.

`AddClientCredentials` keeps one strategy singleton per client name so the token is shared
across scopes and calls. If you construct `OAuthAuthenticationStrategy` manually, create
one instance per client and reuse it, and give it a token client name of its own, never
the name of the client it authenticates, or the first call waits for itself;
`AddClientCredentials` does this for you.

**Changes for existing applications.** `AddClientCredentials` is additive; setting a
strategy manually continues to work. One instance that serves several calls no longer asks
before each of them. Permissions or a client that were withdrawn have an effect only with
the next token.

## Limitations

- `OAuthAuthenticationStrategy` only supports the client-credentials grant and sends no scope.
- A kept token that the receiver rejects before it expires, for example after the signing key was replaced, is still used
  until it is renewed.
- `RestClientServiceBase.GetAsync` puts `queryParams` in the request body rather than
  the URL query string — see `docs/project/known-issues.md` § "`RestClientServiceBase.GetAsync`
  puts query parameters in the request body" before relying on it.

## Related packages

- [`NEvo.Core`](NEvo.Core.md) — the only dependency.
- [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) — builds its REST message dispatch on
  top of this package's HTTP client wrapper (`AddHttpClientServices`).
- [`NEvo.Web.Authorization`](NEvo.Web.Authorization.md) — despite the similar name,
  has no dependency on this package (see that doc's "Dependencies").

## Examples and tests

No dedicated `tests/NEvo.Web.Tests/` project exists in this repository today. `tests/NEvo.Messaging.Web.Tests/` covers the errors and
cancellation of this package through the REST client of messages, the kept tokens in `OAuthAuthenticationStrategyTests`, and
`AddClientCredentials` in `ClientCredentialsTests`.

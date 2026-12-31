using LanguageExt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Web;
using NEvo.Web.Client;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Calls to other services. A service calls as <b>itself</b>, with a client-credentials token of the identity host, never with the
/// token of the user. The receiver grants its permission to <c>service:&lt;ClientId&gt;</c>.
/// <para>
/// Configuration <c>ServiceCalls</c>: <c>TokenEndpoint</c>, <c>ClientId</c>, <c>ClientSecret</c> (user secrets or the
/// environment) and <c>Addresses:&lt;service&gt;</c>.
/// </para>
/// </summary>
public static class BookingServiceCalls
{
    public const string SectionName = "ServiceCalls";

    /// <summary>The name of the HTTP client that gets the tokens.</summary>
    public const string TokenClient = "ServiceCalls/TokenClient";

    // A token is asked for before a message when the kept one has to be renewed, outside the time limit of the client that sends the message.
    private static readonly TimeSpan TokenTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Sends the given commands and queries to <paramref name="service"/>, which is also the name of the HTTP client.
    /// </summary>
    public static IServiceCollection AddBookingServiceDispatcher(
        this IServiceCollection services, IConfiguration configuration, string service, params Type[] messages)
    {
        services.AddRestMessageDispatcher(Client(configuration, service), messages);
        return services.AddClientCredentials(configuration, service);
    }

    /// <summary>Delivers the given events of the outbox to <paramref name="service"/>.</summary>
    public static IServiceCollection AddBookingServiceEventReceiver(
        this IServiceCollection services, IConfiguration configuration, string service, params Type[] events)
    {
        services.AddRestEventReceiver(Client(configuration, service), events);
        return services.AddClientCredentials(configuration, service);
    }

    private static Action<HttpClientServiceConfiguration> Client(IConfiguration configuration, string service)
    {
        var key = $"{SectionName}:Addresses:{service}";
        var address = configuration[key];
        if (string.IsNullOrEmpty(address))
            throw new InvalidOperationException($"Configure the address of the service: {key}.");

        return client =>
        {
            client.Name = service;
            client.BaseAddress = MessagesEndpoint.AddressAt(new Uri(address));
        };
    }

    private static IServiceCollection AddClientCredentials(this IServiceCollection services, IConfiguration configuration, string service)
    {
        services.AddHttpClient(TokenClient, client => client.Timeout = TokenTimeout);

        // One for each called service, so that its token is kept: the options of a client are built again and again.
        services.TryAddKeyedSingleton(service, (provider, _) => new ClientCredentials(provider, configuration.GetSection(SectionName)));

        // After every registration of the client, which sets no authentication.
        services.AddOptions<HttpClientServiceConfiguration>(service).PostConfigure<IServiceProvider>((options, provider) =>
            options.AuthenticationStrategy = provider.GetRequiredKeyedService<ClientCredentials>(service));
        return services;
    }

    // The client factory reads these options itself, so it is resolved when the first message is sent and not while the options
    // are built.
    private sealed class ClientCredentials(IServiceProvider provider, IConfiguration settings) : IAuthenticationStrategy
    {
        private OAuthAuthenticationStrategy? _strategy;
        private object? _gate;

        public Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client)
            => LazyInitializer.EnsureInitialized(ref _strategy, ref _gate, Create).AuthenticateHttpClientAsync(client);

        private OAuthAuthenticationStrategy Create() => new(
            provider.GetRequiredService<IHttpClientServiceFactory>(),
            Options.Options.Create(new HttpClientServiceConfiguration { Name = TokenClient }),
            settings["TokenEndpoint"] ?? "",
            settings["ClientId"] ?? "",
            settings["ClientSecret"] ?? "");
    }
}

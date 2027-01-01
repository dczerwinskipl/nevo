using Microsoft.Extensions.Configuration;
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
    public const string TokenClient = ClientCredentialsOptions.HttpClientName;

    // A token is asked for before a message when the kept one has to be renewed, outside the time limit of the client that sends the message.
    private static readonly TimeSpan TokenTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Sends the given commands and queries to <paramref name="service"/>, which is also the name of the HTTP client.
    /// </summary>
    public static IServiceCollection AddBookingServiceDispatcher(
        this IServiceCollection services, IConfiguration configuration, string service, params Type[] messages)
    {
        services.AddRestMessageDispatcher(Client(configuration, service), messages);
        return services.AddServiceClientCredentials(configuration, service);
    }

    /// <summary>Delivers the given events of the outbox to <paramref name="service"/>.</summary>
    public static IServiceCollection AddBookingServiceEventReceiver(
        this IServiceCollection services, IConfiguration configuration, string service, params Type[] events)
    {
        services.AddRestEventReceiver(Client(configuration, service), events);
        return services.AddServiceClientCredentials(configuration, service);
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

    private static IServiceCollection AddServiceClientCredentials(this IServiceCollection services, IConfiguration configuration, string service)
    {
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName, client => client.Timeout = TokenTimeout);
        return services.AddClientCredentials(service, options => configuration.GetSection(SectionName).Bind(options));
    }
}

using LanguageExt;
using NEvo.ExampleApp.ServiceB.Api.ExampleDomain;
using NEvo.Web.Client;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceBDispatch
{
    private const string Dispatcher = "ServiceB/RestMessageDispatcher";
    private const string TokenClient = "ServiceB/TokenClient";

    /// <summary>
    /// Sends <see cref="ServiceBCommand"/> to ServiceB as <b>this service</b>: with a client-credentials token of the identity host
    /// (<c>ServiceB:TokenEndpoint</c>, <c>ClientId</c>, <c>ClientSecret</c>), never with the token of the calling user. ServiceB grants the
    /// permission to <c>service:&lt;ClientId&gt;</c>. The secret comes from user secrets or the environment.
    /// </summary>
    public static IServiceCollection AddServiceBDispatcher(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRestMessageDispatcher(options =>
        {
            options.Name = Dispatcher;
            options.BaseAddress = new Uri("http://ServiceB/api/messages/");
        }, [typeof(ServiceBCommand)]);

        services.AddHttpClient(TokenClient);
        services.AddOptions<HttpClientServiceConfiguration>(Dispatcher).Configure<IServiceProvider>((options, provider) =>
            options.AuthenticationStrategy = new ClientCredentials(provider, configuration));
        return services;
    }

    // The client factory reads these options itself, so it is resolved when a message is sent and not while the options are built.
    private sealed class ClientCredentials(IServiceProvider provider, IConfiguration configuration) : IAuthenticationStrategy
    {
        public Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client) => new OAuthAuthenticationStrategy(
            provider.GetRequiredService<IHttpClientServiceFactory>(),
            Options.Options.Create(new HttpClientServiceConfiguration { Name = TokenClient }),
            configuration["ServiceB:TokenEndpoint"] ?? "",
            configuration["ServiceB:ClientId"] ?? "",
            configuration["ServiceB:ClientSecret"] ?? "").AuthenticateHttpClientAsync(client);
    }
}

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Web.Client;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>The HTTP client <paramref name="client"/> sends a token of the client-credentials grant. The token is kept until shortly before its end.</summary>
    public static IServiceCollection AddClientCredentials(this IServiceCollection services, string client, Action<ClientCredentialsOptions> configure)
    {
        Check.Null(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(client);
        Check.Null(configure);

        services.AddHttpClient();
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName);
        services.TryAddSingleton<IHttpClientServiceFactory, HttpClientServiceFactory>();
        services.Configure(client, configure);

        var key = new ClientCredentialsStrategyKey(client);
        services.TryAddKeyedSingleton(key, (provider, _) =>
        {
            var options = provider.GetRequiredService<IOptionsMonitor<ClientCredentialsOptions>>().Get(client);
            var tokenFactory = new TokenHttpClientServiceFactory(provider.GetRequiredService<IHttpClientFactory>());
            var timeProvider = provider.GetService<TimeProvider>() ?? TimeProvider.System;
            return new OAuthAuthenticationStrategy(
                tokenFactory,
                Options.Options.Create(new HttpClientServiceConfiguration { Name = ClientCredentialsOptions.HttpClientName }),
                options.TokenEndpoint,
                options.ClientId,
                options.ClientSecret)
            {
                TimeProvider = timeProvider
            };
        });

        services.AddOptions<HttpClientServiceConfiguration>(client)
            .PostConfigure<IServiceProvider>((options, provider) =>
            {
                if (options.AuthenticationStrategy is NoAuthenticationStrategy)
                {
                    options.AuthenticationStrategy = provider.GetRequiredKeyedService<OAuthAuthenticationStrategy>(key);
                }
            });

        return services;
    }

    public static IServiceCollection AddHttpClientService<TService, TClient>(this IServiceCollection serviceCollection, string name, string baseAddress)
        where TService : class
        where TClient : HttpClientServiceBase, TService
    {
        return serviceCollection.AddHttpClientService<TService, TClient>((opts) =>
        {
            opts.Name = name;
            opts.BaseAddress = new Uri(baseAddress);
        });
    }

    public static IServiceCollection AddHttpClientServices(this IServiceCollection serviceCollection, Action<HttpClientServiceConfiguration> configure, out string name)
    {
        serviceCollection.AddHttpClient();
        serviceCollection.TryAddSingleton<IHttpClientServiceFactory, HttpClientServiceFactory>();

        var httpClientConfiguration = new HttpClientServiceConfiguration();
        configure(httpClientConfiguration);
        name = httpClientConfiguration.Name;

        serviceCollection.Configure<HttpClientServiceConfiguration>(name, opts =>
        {
            opts.BaseAddress = httpClientConfiguration.BaseAddress;
            opts.Name = httpClientConfiguration.Name;
            opts.AuthenticationStrategy = httpClientConfiguration.AuthenticationStrategy;
        });
        serviceCollection.AddHttpClient(httpClientConfiguration.Name, action => action.BaseAddress = httpClientConfiguration.BaseAddress);

        return serviceCollection;
    }

    public static IServiceCollection AddHttpClientService<TService, TClient>(this IServiceCollection serviceCollection, Action<HttpClientServiceConfiguration> configure)
        where TService : class
        where TClient : HttpClientServiceBase, TService
    {
        serviceCollection.AddHttpClientServices(configure, out var name);
        serviceCollection.AddScoped<TService, TClient>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptionsSnapshot<HttpClientServiceConfiguration>>().Get(name) ?? new();
            return (TClient)ActivatorUtilities.CreateInstance(serviceProvider, typeof(TClient), Options.Options.Create(options));
        });

        return serviceCollection;
    }
}

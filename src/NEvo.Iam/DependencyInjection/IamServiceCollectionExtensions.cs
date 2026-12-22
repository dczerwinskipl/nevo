using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Core;
using NEvo.Iam;
using NEvo.Authorization;
using NEvo.Iam.Management;
using NEvo.Iam.Persistence;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class IamServiceCollectionExtensions
{
    /// <summary>
    /// Registers NEvo.Iam: <see cref="IamOptions"/> (section <c>Iam</c>), the persistence boundary configured through
    /// <see cref="IamBuilder.UseDbContext"/>, NEvo.Audit with the message integration (<c>AddNevoAudit</c>, <c>AddMessageAudit</c>), the
    /// audit log of store <see cref="IamPersistence.StoreKey"/> and the startup validation of the rejected persistence
    /// configurations. <c>AuditOptions.ApplicationContext</c> and <c>FailureWriteTimeout</c> are set from
    /// <c>Iam:ApplicationSource</c> and <c>Iam:FailureAuditTimeout</c> when the host left them unset. Messaging, transactional
    /// messaging and its EF transaction provider are composed by the host, which also registers the <c>nevo-audit</c> health check
    /// (<c>AddHealthChecks().AddCheck&lt;NevoAuditHealthCheck&gt;(NevoAuditHealthCheck.Name)</c>).
    /// </summary>
    public static IServiceCollection AddNevoIam(this IServiceCollection services, IConfiguration configuration, Action<IamBuilder> configure)
    {
        Check.Null(services);
        Check.Null(configuration);
        Check.Null(configure);

        var state = services.FirstOrDefault(d => d.ServiceType == typeof(IamRegistrationState))?.ImplementationInstance as IamRegistrationState;
        var first = state is null;
        state ??= new IamRegistrationState { Services = services };

        if (first)
        {
            services.AddSingleton(state);
            services.AddSingleton(state.Handlers);
            services.AddSingleton(state.Definitions);
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IIamModelContributor, IamManagementModelContributor>());

            // Startup sync (catalog, templates, iam-administrator). Hosted services start in registration order, so a bootstrap
            // service registered after this one runs after provisioning completes.
            services.AddSingleton<IamCatalogSync>();
            services.AddSingleton<Microsoft.Extensions.Hosting.IHostedService>(sp => sp.GetRequiredService<IamCatalogSync>());
            services.AddSingleton<IamBootstrap>();
            services.AddSingleton<Microsoft.Extensions.Hosting.IHostedService>(sp => sp.GetRequiredService<IamBootstrap>());

            // The management commands and queries: discovered by the host's messaging (AddCommands, AddQueries); each command
            // handler is an IAM handler for startup validation (row 4).
            services.TryAddScoped<IamManagementService>();
            services.TryAddScoped<IamQueryService>();
            services.Configure<MessageHandlerExtractorConfiguration>(o =>
            {
                foreach (var handler in IamHandlerTypes.Commands.Concat(IamHandlerTypes.Queries))
                    o.Handlers.Add(handler);
            });
            foreach (var handler in IamHandlerTypes.Commands)
                state.Handlers.Add(handler);
            services.AddOptions<IamOptions>().Configure(o => IamOptions.Bind(configuration, o)).ValidateOnStart();
            services.AddSingleton<IValidateOptions<IamOptions>>(sp => new IamStartupValidator(state, sp));

            services.TryAddSingleton(TimeProvider.System);

            services.AddNevoAudit(audit =>
            {
                audit.Configure(options => ApplyDefaults(options, configuration));
                audit.AddMessageAudit();
            });
        }

        configure(new IamBuilder(services, state));
        return services;
    }

    private static void ApplyDefaults(AuditOptions options, IConfiguration configuration)
    {
        var section = configuration.GetSection(IamOptions.SectionName);
        if (options.ApplicationContext is null && section[IamOptions.ApplicationSourceKey] is { } source)
            options.ApplicationContext = source;

        if (options.FailureWriteTimeout == new AuditOptions().FailureWriteTimeout
            && section[IamOptions.FailureAuditTimeoutKey] is { } timeout)
            options.FailureWriteTimeout = TimeSpan.Parse(timeout, System.Globalization.CultureInfo.InvariantCulture);
    }
}

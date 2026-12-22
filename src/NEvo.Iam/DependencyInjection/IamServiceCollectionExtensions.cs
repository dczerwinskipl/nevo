using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Iam;
using NEvo.Iam.Audit;
using NEvo.Iam.Operations;
using NEvo.Iam.Persistence;
using NEvo.Messaging.Handling;
using NEvo.Iam.Outcomes;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static class IamServiceCollectionExtensions
{
    /// <summary>
    /// Registers NEvo.Iam: <see cref="IamOptions"/> (section <c>Iam</c>), the persistence boundary configured through
    /// <see cref="IamBuilder.UseDbContext"/>, the success and failure audit writers, <see cref="IIamOperations"/>, the IAM
    /// lifecycle observer and handler middlewares (stages 150 and 460), the <c>nevo-iam-audit</c> health check and the startup validation of the rejected
    /// persistence configurations. Messaging, transactional messaging and its EF transaction provider are composed by the host.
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
            services.AddOptions<IamOptions>().Configure(o => IamOptions.Bind(configuration, o)).ValidateOnStart();
            services.AddSingleton<IValidateOptions<IamOptions>>(sp => new IamStartupValidator(state, sp));

            services.TryAddSingleton(TimeProvider.System);
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IIamModelContributor, IamAuditModelContributor>());

            state.AuditWriterDescriptor = ServiceDescriptor.Scoped<IIamAuditWriter>(sp => new IamAuditWriter(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IExecutionScopeAccessor>()));
            services.Add(state.AuditWriterDescriptor);
            state.FailureWriterDescriptor = ServiceDescriptor.Singleton<IIamFailureAuditWriter>(sp => new IamFailureAuditWriter(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IOptions<IamOptions>>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IamAuditHealth>(),
                sp.GetService<ILoggerFactory>()));
            services.Add(state.FailureWriterDescriptor);

            services.TryAddSingleton<IamAuditHealth>();
            services.AddHealthChecks().AddCheck<IamAuditHealthCheck>(IamAuditHealthCheck.Name, HealthStatus.Degraded);

            services.TryAddSingleton(sp => new IamRuntime(
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<IamOptions>>(),
                sp.GetRequiredService<IIamFailureAuditWriter>(),
                state.Handlers,
                sp.GetService<ILoggerFactory>()));
            services.TryAddScoped<IIamOperations>(sp => new IamOperations(sp, sp.GetRequiredService<IamRuntime>()));
            services.TryAddSingleton(sp => new IamOutcomeObserver(sp.GetRequiredService<IamRuntime>(), sp.GetService<ILoggerFactory>()));
            services.AddSingleton<IExecutionLifecycleObserver>(sp => sp.GetRequiredService<IamOutcomeObserver>());

            AddMiddlewares(services, state);
        }

        configure(new IamBuilder(services, state));
        return services;
    }

    private static void AddMiddlewares(IServiceCollection services, IamRegistrationState state)
    {
        // Handler stages 150 and 460 apply to IAM handlers only.
        services.TryAddScoped(sp => new IamOperationEntryMiddleware(sp.GetRequiredService<IamRuntime>(), sp.GetRequiredService<IExecutionScopeAccessor>()));
        services.TryAddScoped(sp => new IamOperationExecutionMiddleware(sp.GetRequiredService<IamRuntime>(), sp.GetRequiredService<IExecutionScopeAccessor>()));
        services.AddScoped(sp => new MessageProcessingHandlerMiddlewareConfig(
            sp.GetRequiredService<IamOperationEntryMiddleware>(),
            input => state.Handlers.Contains(input.MessageHandler.HandlerDescription.HandlerType),
            IamOperationEntryMiddleware.Order));
        services.AddScoped(sp => new MessageProcessingHandlerMiddlewareConfig(
            sp.GetRequiredService<IamOperationExecutionMiddleware>(),
            input => state.Handlers.Contains(input.MessageHandler.HandlerDescription.HandlerType),
            IamOperationExecutionMiddleware.Order));
    }
}

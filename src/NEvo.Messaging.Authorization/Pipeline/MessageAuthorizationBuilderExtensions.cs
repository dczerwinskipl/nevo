using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Authorization.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static class MessageAuthorizationBuilderExtensions
{
    /// <summary>
    /// Installs message authorization: <see cref="AuthorizationContextMiddleware"/> (message stage 300),
    /// <see cref="PermissionEnforcementMiddleware"/> (handler stage 200), the optional <see cref="ScopedAccessGuardMiddleware"/>,
    /// the message-aware execution state provider and the inbound header policy that rejects <c>nevo-auth-*</c> headers.
    /// </summary>
    public static NevoAuthorizationBuilder AddMessageAuthorization(this NevoAuthorizationBuilder builder, Action<MessageAuthorizationOptions>? configure = null)
    {
        Check.Null(builder);
        var services = builder.Services;

        var options = new MessageAuthorizationOptions();
        configure?.Invoke(options);
        var guard = options.EnableScopedAccessGuard;
        services.Configure<MessageAuthorizationOptions>(o => o.EnableScopedAccessGuard = guard);

        if (!services.Any(d => d.ServiceType == typeof(MessageAuthorizationMarker)))
        {
            services.AddSingleton(new MessageAuthorizationMarker());
            services.TryAddSingleton<IMessageContextAccessor, MessageContextAccessor>();
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.TryAddSingleton<AuthorizationFrameStack>();
            services.TryAddScoped<MessageExecutionStateProvider>();
            services.Replace(ServiceDescriptor.Scoped<IAuthorizationExecutionStateProvider>(sp => sp.GetRequiredService<MessageExecutionStateProvider>()));
            services.Replace(ServiceDescriptor.Singleton<IInboundHeaderPolicy, RejectDelegationInboundHeaderPolicy>());

            services.TryAddScoped(sp => new AuthorizationContextMiddleware(sp.GetRequiredService<MessageExecutionStateProvider>()));
            services.TryAddScoped(sp => new PermissionEnforcementMiddleware(
                sp.GetRequiredService<IAuthorizer>(),
                sp.GetRequiredService<IAuthorizationExecutionStateProvider>(),
                sp.GetRequiredService<BindingRegistry>()));
            services.AddMessageProcessingMiddleware<AuthorizationContextMiddleware>(MessageProcessingStage.Authorization);
            services.AddMessageProcessingHandlerMiddleware<PermissionEnforcementMiddleware>(MessageProcessingHandlerStage.Authorization);
            services.TryAddScoped<IOperationCaller, AuthorizationOperationCaller>();

            services.AddSingleton<IValidateOptions<MessageAuthorizationOptions>, MessageAuthorizationStartupValidator>();
            services.AddOptions<MessageAuthorizationOptions>().ValidateOnStart();
        }

        if (guard && !services.Any(d => d.ServiceType == typeof(ScopedAccessGuardMiddleware)))
        {
            services.AddMessageProcessingHandlerMiddleware<ScopedAccessGuardMiddleware>(ScopedAccessGuardMiddleware.Order);
        }

        return builder;
    }

    private sealed class MessageAuthorizationMarker;
}

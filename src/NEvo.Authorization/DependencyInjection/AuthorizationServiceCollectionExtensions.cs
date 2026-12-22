using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Authorization.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static class AuthorizationServiceCollectionExtensions
{
    public static IServiceCollection AddNevoAuthorization(this IServiceCollection services, Action<NevoAuthorizationBuilder> configure)
    {
        Check.Null(services);
        Check.Null(configure);

        var builder = new NevoAuthorizationBuilder(services);
        configure(builder);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthorizationFrameStack>();
        services.TryAddSingleton<IExecutionIdentityScope, ExecutionIdentityScope>();
        services.TryAddSingleton<BindingRegistry>();
        services.TryAddScoped<IAuthorizationExecutionStateProvider, FrameExecutionStateProvider>();
        services.TryAddTransient<ICurrentIdentity, CurrentIdentity>();
        services.TryAddScoped<AccessSnapshotResolver>();
        services.TryAddScoped<IAuthorizer, Authorizer>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizedQueryExecutor, EnumerableQueryExecutor>());
        services.TryAddSingleton<IPermissionRegistry>(_ => PermissionRegistry.Build(builder.DefinitionTypes));
        services.AddSingleton<IValidateOptions<NevoAuthorizationOptions>>(new AuthorizationStartupValidator(services, builder));
        services.AddOptions<NevoAuthorizationOptions>().ValidateOnStart();

        return services;
    }
}

internal sealed class AuthorizationStartupValidator(IServiceCollection services, NevoAuthorizationBuilder builder)
    : IValidateOptions<NevoAuthorizationOptions>
{
    public ValidateOptionsResult Validate(string? name, NevoAuthorizationOptions options)
    {
        // Registry construction validates ids, dimension formats, duplicates and conflicts.
        var registry = PermissionRegistry.Build(builder.DefinitionTypes);

        var providers = services.Count(d => d.ServiceType == typeof(IAccessProvider) && !d.IsKeyedService);
        if (providers == 0)
            throw new AuthorizationConfigurationException("No IAccessProvider is registered. Call UseLocalRoles(...) or UseAccessProvider<T>().");
        if (providers > 1)
            throw new AuthorizationConfigurationException($"Exactly one IAccessProvider must be registered, found {providers}.");

        if (options.StrictGrantDiagnostics && builder.LocalRoles is { } localRoles)
        {
            var provider = new LocalRoleAccessProvider(localRoles.Build());
            var source = provider.StaticSource();
            var diagnostics = GrantNormalizer.Normalize(source, registry).Diagnostics
                .Select(d => $"{d.Kind}: {d.Message}")
                .Concat(source.Roles
                    .SelectMany(r => r.Permissions.Select(p => (r.RoleId, Permission: p)))
                    .Where(x => registry.Find(x.Permission).IsNone)
                    .Select(x => $"{GrantDiagnosticKind.UnknownPermission}: Role '{x.RoleId}' grants unregistered permission '{x.Permission}'."))
                .ToList();
            if (diagnostics.Count > 0)
                throw new AuthorizationConfigurationException(
                    "Local role grant diagnostics (StrictGrantDiagnostics):" + Environment.NewLine +
                    string.Join(Environment.NewLine, diagnostics));
        }

        return ValidateOptionsResult.Success;
    }
}

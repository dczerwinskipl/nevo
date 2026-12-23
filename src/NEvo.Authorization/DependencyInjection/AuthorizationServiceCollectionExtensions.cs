using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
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
        services.AddSingleton<IValidateOptions<NevoAuthorizationOptions>>(provider => new AuthorizationStartupValidator(
            services, builder, provider.GetService<ILogger<AuthorizationStartupValidator>>()));
        services.AddOptions<NevoAuthorizationOptions>().ValidateOnStart();

        return services;
    }
}

internal sealed class AuthorizationStartupValidator(
    IServiceCollection services,
    NevoAuthorizationBuilder builder,
    ILogger<AuthorizationStartupValidator>? logger = null)
    : IValidateOptions<NevoAuthorizationOptions>
{
    private int _warned;

    public ValidateOptionsResult Validate(string? name, NevoAuthorizationOptions options)
    {
        // Registry construction validates ids, dimension formats, duplicates and conflicts.
        var registry = PermissionRegistry.Build(builder.DefinitionTypes);

        var providers = services.Count(d => d.ServiceType == typeof(IAccessProvider) && !d.IsKeyedService);
        if (providers == 0)
            throw new AuthorizationConfigurationException("No IAccessProvider is registered. Call UseLocalRoles(...) or UseAccessProvider<T>().");
        if (providers > 1)
            throw new AuthorizationConfigurationException($"Exactly one IAccessProvider must be registered, found {providers}.");

        if (builder.LocalRoles is { } localRoles)
        {
            var definition = localRoles.Build();
            if (options.StrictGrantDiagnostics)
                ThrowOnDiagnostics(definition, registry);
            else
                Warn(definition);
        }

        return ValidateOptionsResult.Success;
    }

    // Options can be validated again (IOptionsSnapshot, IOptionsMonitor); the configuration is static, so it is logged once.
    private void Warn(LocalRolesDefinition definition)
    {
        if (logger is null || Interlocked.Exchange(ref _warned, 1) != 0)
            return;

        foreach (var diagnostic in definition.Diagnostics)
            logger.LogWarning("Authorization grant diagnostic {Kind}: {Message}", diagnostic.Kind, diagnostic.Message);
    }

    private static void ThrowOnDiagnostics(LocalRolesDefinition definition, IPermissionRegistry registry)
    {
        var provider = new LocalRoleAccessProvider(definition);
        var source = provider.StaticSource();
        var diagnostics = definition.Diagnostics
            .Concat(GrantNormalizer.Normalize(source, registry).Diagnostics)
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
}

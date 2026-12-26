using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

public sealed class NevoAuthorizationOptions
{
    /// <summary>Maximum age of a resolved access snapshot (measured with the DI <see cref="TimeProvider"/>).</summary>
    public TimeSpan AccessSnapshotMaxAge { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Local roles: grant diagnostics fail startup.</summary>
    public bool StrictGrantDiagnostics { get; set; }
}

public sealed class NevoAuthorizationBuilder
{
    private readonly List<Type> _definitionTypes = [];
    private readonly List<Assembly> _scannedAssemblies = [];
    private LocalRolesBuilder? _localRoles;

    internal NevoAuthorizationBuilder(IServiceCollection services) => Services = services;

    public IServiceCollection Services { get; }

    internal IReadOnlyList<Type> DefinitionTypes => _definitionTypes;

    internal IReadOnlyList<Assembly> ScannedAssemblies => _scannedAssemblies;

    internal LocalRolesBuilder? LocalRoles => _localRoles;

    public NevoAuthorizationBuilder AddPermission<TPermission>() where TPermission : IPermissionDefinition
    {
        _definitionTypes.Add(typeof(TPermission));
        return this;
    }

    /// <summary>Registers the concrete <see cref="IPermissionDefinition"/> types of exactly this assembly (any visibility).</summary>
    public NevoAuthorizationBuilder AddPermissionsFrom(Assembly assembly)
    {
        Check.Null(assembly);
        _scannedAssemblies.Add(assembly);
        _definitionTypes.AddRange(PermissionRegistry.ScanAssembly(assembly));
        return this;
    }

    public NevoAuthorizationBuilder AddScopeBindings<TProvider>() where TProvider : class, IScopeBindingProvider
    {
        Services.AddSingleton<IScopeBindingProvider, TProvider>();
        return this;
    }

    public NevoAuthorizationBuilder UseLocalRoles(Action<LocalRolesBuilder> configure)
    {
        Check.Null(configure);
        if (_localRoles is null)
        {
            _localRoles = new LocalRolesBuilder();
            var roles = _localRoles;
            Services.AddSingleton<IAccessProvider>(_ => new LocalRoleAccessProvider(roles.Build()));
        }

        configure(_localRoles);
        return this;
    }

    public NevoAuthorizationBuilder UseAccessProvider<TProvider>() where TProvider : class, IAccessProvider
    {
        Services.AddScoped<IAccessProvider, TProvider>();
        return this;
    }

    public NevoAuthorizationBuilder Configure(Action<NevoAuthorizationOptions> configure)
    {
        Services.Configure(Check.Null(configure));
        return this;
    }
}

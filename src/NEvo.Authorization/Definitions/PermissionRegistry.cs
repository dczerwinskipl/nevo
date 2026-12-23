using NEvo.Authorization.Extensibility;
using System.Reflection;

namespace NEvo.Authorization;

internal sealed class PermissionRegistry : IPermissionRegistry
{
    private readonly Dictionary<PermissionId, (Type Type, PermissionDescriptor Descriptor)> _byId;

    private PermissionRegistry(Dictionary<PermissionId, (Type Type, PermissionDescriptor Descriptor)> byId)
    {
        _byId = byId;
        All = byId.Values.Select(d => d.Descriptor).ToList();
    }

    public IReadOnlyCollection<PermissionDescriptor> All { get; }

    public Option<PermissionDescriptor> Find(PermissionId id)
        => id.Value is not null && _byId.TryGetValue(id, out var definition) ? definition.Descriptor : Option<PermissionDescriptor>.None;

    /// <summary>The definition type of every registered permission.</summary>
    internal IEnumerable<(PermissionId Id, Type Type)> DefiningTypes => _byId.Select(d => (d.Key, d.Value.Type));

    /// <summary>Builds and validates the registry from definition types. Throws <see cref="AuthorizationConfigurationException"/>.</summary>
    public static PermissionRegistry Build(IEnumerable<Type> definitionTypes)
    {
        var errors = new List<string>();
        var byId = new Dictionary<PermissionId, (Type Type, PermissionDescriptor Descriptor)>();
        var dimensionTypes = new Dictionary<string, (Type ValueType, PermissionId Owner)>();

        foreach (var type in definitionTypes.Distinct())
        {
            PermissionDescriptor descriptor;
            try
            {
                descriptor = ReadDescriptor(type);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                var inner = ex;
                while (inner is TargetInvocationException or TypeInitializationException && inner.InnerException is not null)
                    inner = inner.InnerException;
                errors.Add($"Permission definition '{type.FullName}' is invalid: {inner.Message}");
                continue;
            }

            if (descriptor is null || descriptor.Id.Value is null)
            {
                errors.Add($"Permission definition '{type.FullName}' returned no descriptor or id.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(descriptor.DisplayName))
                errors.Add($"Permission '{descriptor.Id}' ({type.FullName}) has an empty display name.");

            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var dimension in descriptor.Dimensions ?? Array.Empty<ScopeDimension>())
            {
                if (dimension is null || !seen.Add(dimension.Id))
                {
                    errors.Add($"Permission '{descriptor.Id}' ({type.FullName}) declares a null or duplicate scope dimension.");
                    continue;
                }

                if (dimensionTypes.TryGetValue(dimension.Id, out var existing))
                {
                    if (existing.ValueType != dimension.ValueType)
                        errors.Add($"Scope dimension '{dimension.Id}' is declared with conflicting value types: '{existing.ValueType}' by '{existing.Owner}' and '{dimension.ValueType}' by '{descriptor.Id}'.");
                }
                else
                {
                    dimensionTypes[dimension.Id] = (dimension.ValueType, descriptor.Id);
                }
            }

            if (byId.TryGetValue(descriptor.Id, out var other))
            {
                var kind = Same(other.Descriptor, descriptor) ? "duplicate" : "conflicting";
                errors.Add($"Permission id '{descriptor.Id}' has {kind} definitions: '{other.Type.FullName}' and '{type.FullName}'.");
                continue;
            }

            byId[descriptor.Id] = (type, descriptor);
        }

        if (errors.Count > 0)
            throw new AuthorizationConfigurationException("Invalid permission definitions:" + Environment.NewLine + string.Join(Environment.NewLine, errors));

        return new PermissionRegistry(byId);
    }

    /// <summary>The definition types of exactly this assembly: concrete, non-generic types implementing <see cref="IPermissionDefinition"/>.</summary>
    public static IEnumerable<Type> ScanAssembly(Assembly assembly)
        => LoadTypes(assembly)
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false }
                        && typeof(IPermissionDefinition).IsAssignableFrom(t));

    private static Type[] LoadTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null).ToArray()!;
        }
    }

    private static bool Same(PermissionDescriptor a, PermissionDescriptor b)
        => a.DisplayName == b.DisplayName
           && a.Group == b.Group
           && a.Dimensions.Select(d => (d.Id, d.ValueType)).SequenceEqual(b.Dimensions.Select(d => (d.Id, d.ValueType)));

    private static PermissionDescriptor ReadDescriptor(Type type)
        => (PermissionDescriptor)typeof(PermissionRegistry)
            .GetMethod(nameof(ReadDescriptorOf), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type)
            .Invoke(null, null)!;

    private static PermissionDescriptor ReadDescriptorOf<T>() where T : IPermissionDefinition => T.Descriptor;
}

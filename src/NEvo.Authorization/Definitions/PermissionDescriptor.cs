namespace NEvo.Authorization;

public sealed record PermissionDescriptor(
    PermissionId Id,
    string DisplayName,
    string? Group,
    IReadOnlyList<ScopeDimension> Dimensions)
{
    public bool IsScoped => Dimensions.Count > 0;
}

public static class Permission
{
    public static PermissionDescriptorBuilder Define(string id, string displayName)
        => new(PermissionId.Parse(id), displayName);
}

public sealed class PermissionDescriptorBuilder
{
    private readonly PermissionId _id;
    private readonly string _displayName;
    private string? _group;
    private ScopeDimension[] _dimensions = [];

    internal PermissionDescriptorBuilder(PermissionId id, string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name must not be empty.", nameof(displayName));
        _id = id;
        _displayName = displayName;
    }

    public PermissionDescriptorBuilder InGroup(string group)
    {
        _group = group;
        return this;
    }

    public PermissionDescriptorBuilder ScopedBy(params ScopeDimension[] dimensions)
    {
        _dimensions = [.. dimensions];
        return this;
    }

    private PermissionDescriptor Build() => new(_id, _displayName, _group, _dimensions);

    public static implicit operator PermissionDescriptor(PermissionDescriptorBuilder builder) => builder.Build();
}

public interface IPermissionDefinition
{
    static abstract PermissionDescriptor Descriptor { get; }
}

public interface IRequirePermission
{
    PermissionDescriptor Permission { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute<TPermission> : Attribute, IRequirePermission
    where TPermission : IPermissionDefinition
{
    public PermissionDescriptor Permission => TPermission.Descriptor;
}

public interface IPermissionRegistry
{
    IReadOnlyCollection<PermissionDescriptor> All { get; }

    Option<PermissionDescriptor> Find(PermissionId id);
}

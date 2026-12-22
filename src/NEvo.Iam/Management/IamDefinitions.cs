using System.Security.Cryptography;
using System.Text;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Management;

/// <summary>An application or system role template (G2).</summary>
internal sealed record RoleTemplate(string TemplateId, string DisplayName, IReadOnlyList<PermissionId> Permissions, bool IsSystem)
{
    public string Hash => IamHashing.Hash("template", DisplayName, string.Join(",", Permissions.Select(p => p.Value).Order(StringComparer.Ordinal)));
}

/// <summary>
/// The registration-time definitions of NEvo.Iam: the IAM management permissions (identified by their defining types and
/// assemblies, DEC-17) and the application role templates. Singleton.
/// </summary>
internal sealed class IamDefinitions
{
    public const string AdministratorTemplateId = "iam-administrator";

    private readonly List<Type> _managementTypes =
    [
        typeof(ReadCatalog), typeof(ReadRoles), typeof(ManageRoles), typeof(ReadAccess), typeof(ManageAccess), typeof(ReadAudit)
    ];

    private readonly List<RoleTemplate> _templates = [];

    public void AddManagementPermission(Type definition)
    {
        lock (_managementTypes)
        {
            if (!_managementTypes.Contains(definition))
                _managementTypes.Add(definition);
        }
    }

    public void AddTemplate(RoleTemplate template)
    {
        lock (_templates)
        {
            if (_templates.Any(t => t.TemplateId == template.TemplateId))
                throw new ArgumentException($"Role template '{template.TemplateId}' is already registered.", nameof(template));
            if (template.TemplateId == AdministratorTemplateId)
                throw new ArgumentException($"'{AdministratorTemplateId}' is the system role template of NEvo.Iam.", nameof(template));
            _templates.Add(template);
        }
    }

    public IReadOnlyList<RoleTemplate> Templates
    {
        get { lock (_templates) { return [.. _templates]; } }
    }

    /// <summary>The definition types of the IAM management permissions.</summary>
    public IReadOnlyList<Type> ManagementTypes
    {
        get { lock (_managementTypes) { return [.. _managementTypes]; } }
    }

    /// <summary>The ids of the IAM management permissions, by defining type.</summary>
    public IReadOnlyList<PermissionId> ManagementPermissions
        => [.. ManagementTypes.Select(ReadId)];

    /// <summary>Whether a permission is an IAM management permission (not a business permission), by its defining type.</summary>
    public bool IsManagementPermission(PermissionId id) => ManagementPermissions.Contains(id);

    /// <summary>The system template: only the IAM management permissions, unscoped.</summary>
    public RoleTemplate AdministratorTemplate()
        => new(AdministratorTemplateId, "IAM administrator", ManagementPermissions, IsSystem: true);

    private static PermissionId ReadId(Type definition)
        => ((PermissionDescriptor)typeof(IamDefinitions).GetMethod(nameof(ReadDescriptor), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(definition).Invoke(null, null)!).Id;

    private static PermissionDescriptor ReadDescriptor<T>() where T : IPermissionDefinition => T.Descriptor;
}

internal static class IamHashing
{
    public static string Hash(params string[] parts)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", parts)))).ToLowerInvariant();

    public static string Hash(PermissionDescriptor descriptor)
        => Hash(
            "permission",
            descriptor.Id.Value,
            descriptor.DisplayName,
            descriptor.Group ?? string.Empty,
            string.Join(",", descriptor.Dimensions.Select(d => $"{d.Id}:{d.ValueType.FullName}").Order(StringComparer.Ordinal)));
}

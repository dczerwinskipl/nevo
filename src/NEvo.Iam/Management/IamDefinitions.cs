using System.Security.Cryptography;
using System.Text;
using NEvo.Authorization;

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

    /// <summary>The only assemblies that may define IAM management permissions.</summary>
    private static readonly string[] ManagementAssemblies = ["NEvo.Iam", "NEvo.Iam.Identity"];

    private readonly List<PermissionDescriptor> _management =
    [
        ReadCatalog.Descriptor, ReadRoles.Descriptor, ManageRoles.Descriptor, ReadAccess.Descriptor, ManageAccess.Descriptor, ReadAudit.Descriptor
    ];

    private readonly List<RoleTemplate> _templates = [];

    /// <summary>Adds an unscoped permission of a trusted IAM assembly; anything else is a programmer error.</summary>
    public void AddManagementPermission<TPermission>() where TPermission : IPermissionDefinition
    {
        var descriptor = TPermission.Descriptor;
        RequireUnscoped(descriptor);

        if (!IsDefinedInIam(typeof(TPermission)))
            throw new ArgumentException(
                $"'{typeof(TPermission).FullName}' is not an IAM management permission: its assembly '{typeof(TPermission).Assembly.GetName().Name}' is not an IAM assembly.", nameof(TPermission));

        lock (_management)
        {
            if (!_management.Contains(descriptor))
                _management.Add(descriptor);
        }
    }

    /// <summary>Whether a permission definition type is in one of the assemblies that may define IAM management permissions.</summary>
    public static bool IsDefinedInIam(Type definition)
        => ManagementAssemblies.Contains(definition.Assembly.GetName().Name, StringComparer.Ordinal);

    internal static void RequireUnscoped(PermissionDescriptor descriptor)
    {
        if (descriptor.IsScoped)
            throw new ArgumentException($"IAM management permission '{descriptor.Id}' declares scope dimensions; it must be unscoped.");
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

    /// <summary>The definitions of the IAM management permissions.</summary>
    public IReadOnlyList<PermissionDescriptor> ManagementDescriptors
    {
        get { lock (_management) { return [.. _management]; } }
    }

    /// <summary>The ids of the IAM management permissions.</summary>
    public IReadOnlyList<PermissionId> ManagementPermissions
        => [.. ManagementDescriptors.Select(d => d.Id)];

    /// <summary>Whether a permission is an IAM management permission (not a business permission).</summary>
    public bool IsManagementPermission(PermissionId id) => ManagementPermissions.Contains(id);

    /// <summary>The system template: only the IAM management permissions, unscoped.</summary>
    public RoleTemplate AdministratorTemplate()
        => new(AdministratorTemplateId, "IAM administrator", ManagementPermissions, IsSystem: true);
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

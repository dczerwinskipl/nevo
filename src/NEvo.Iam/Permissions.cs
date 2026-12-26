using NEvo.Authorization;

namespace NEvo.Iam;

/// <summary>Reads the permission catalog (<c>iam.catalog.read</c>). IAM management permission, unscoped.</summary>
public sealed class ReadCatalog : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.catalog.read", "Read the permission catalog").InGroup("IAM");
}

/// <summary>Reads roles and role template proposals (<c>iam.roles.read</c>).</summary>
public sealed class ReadRoles : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.roles.read", "Read roles").InGroup("IAM");
}

/// <summary>Creates, edits and deletes roles and decides role template proposals (<c>iam.roles.manage</c>).</summary>
public sealed class ManageRoles : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.roles.manage", "Manage roles").InGroup("IAM");
}

/// <summary>Reads role assignments, direct grants and effective access (<c>iam.access.read</c>).</summary>
public sealed class ReadAccess : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.access.read", "Read access").InGroup("IAM");
}

/// <summary>Assigns and revokes roles and direct grants (<c>iam.access.manage</c>).</summary>
public sealed class ManageAccess : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.access.manage", "Manage access").InGroup("IAM");
}

/// <summary>Reads the IAM audit log (<c>iam.audit.read</c>).</summary>
public sealed class ReadAudit : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.audit.read", "Read the IAM audit log").InGroup("IAM");
}

using NEvo.Authorization;

namespace Shop.Configuration.Authorization;

public sealed class ManageConfiguration : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.manage", "Manage configuration"); }
public sealed class ReadConfigurationAudit : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.audit.read", "Read the configuration audit trail"); }

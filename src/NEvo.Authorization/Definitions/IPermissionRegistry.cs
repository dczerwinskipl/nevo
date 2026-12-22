using NEvo.Core;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

public interface IPermissionRegistry
{
    IReadOnlyCollection<PermissionDescriptor> All { get; }

    Option<PermissionDescriptor> Find(PermissionId id);
}

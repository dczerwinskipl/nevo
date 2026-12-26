using NEvo.Authorization;

namespace NEvo.EventSourcingExample.Documents.Api.Authorization;

/// <summary>The permission required to approve a document. It has no scope: a single global permission is enough here.</summary>
public sealed class ApproveDocuments : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("documents.approve", "Approve documents").InGroup("documents");
}

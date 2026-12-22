using NEvo.Audit;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Management;

// IAM command handlers: each is an audited operation (NEvo.Messaging.Audit stages 150/460) in one coordinator transaction on
// "nevo-iam" (the same TransactionPolicy model as direct calls). Failures are returned as Left and classified by the NEvo.Audit
// observer; successes record their own events through IAuditLog.

[Audited("iam.roles.create")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class CreateRoleHandler(IamManagementService management) : ICommandHandler<CreateRole>
{
    public Task<Either<Exception, Unit>> HandleAsync(CreateRole message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.CreateRoleAsync(message, cancellationToken);
}

[Audited("iam.roles.update-permissions")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class UpdateRolePermissionsHandler(IamManagementService management) : ICommandHandler<UpdateRolePermissions>
{
    public Task<Either<Exception, Unit>> HandleAsync(UpdateRolePermissions message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.UpdateRolePermissionsAsync(message, cancellationToken);
}

[Audited("iam.role-template-proposals.apply")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ApplyRoleTemplateProposalHandler(IamManagementService management) : ICommandHandler<ApplyRoleTemplateProposal>
{
    public Task<Either<Exception, Unit>> HandleAsync(ApplyRoleTemplateProposal message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.ApplyProposalAsync(message, cancellationToken);
}

[Audited("iam.role-template-proposals.dismiss")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class DismissRoleTemplateProposalHandler(IamManagementService management) : ICommandHandler<DismissRoleTemplateProposal>
{
    public Task<Either<Exception, Unit>> HandleAsync(DismissRoleTemplateProposal message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.DismissProposalAsync(message, cancellationToken);
}

[Audited("iam.access.assign-role")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class AssignRoleHandler(IamManagementService management) : ICommandHandler<AssignRole>
{
    public Task<Either<Exception, Unit>> HandleAsync(AssignRole message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.AssignRoleAsync(message, cancellationToken);
}

[Audited("iam.access.revoke-assignment")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RevokeAssignmentHandler(IamManagementService management) : ICommandHandler<RevokeAssignment>
{
    public Task<Either<Exception, Unit>> HandleAsync(RevokeAssignment message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.RevokeAssignmentAsync(message, cancellationToken);
}

[Audited("iam.access.grant-permission")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class GrantPermissionHandler(IamManagementService management) : ICommandHandler<GrantPermission>
{
    public Task<Either<Exception, Unit>> HandleAsync(GrantPermission message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.GrantPermissionAsync(message, cancellationToken);
}

[Audited("iam.access.revoke-grant")]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RevokeGrantHandler(IamManagementService management) : ICommandHandler<RevokeGrant>
{
    public Task<Either<Exception, Unit>> HandleAsync(RevokeGrant message, IMessageContext messageContext, CancellationToken cancellationToken)
        => management.RevokeGrantAsync(message, cancellationToken);
}

internal sealed class GetCatalogHandler(IamQueryService queries) : IQueryHandler<GetCatalog, CatalogDto>
{
    public Task<Either<Exception, CatalogDto>> HandleAsync(GetCatalog query, IMessageContext messageContext, CancellationToken cancellationToken)
        => queries.GetCatalogAsync(cancellationToken);
}

internal sealed class GetRolesHandler(IamQueryService queries) : IQueryHandler<GetRoles, IReadOnlyList<RoleDto>>
{
    public Task<Either<Exception, IReadOnlyList<RoleDto>>> HandleAsync(GetRoles query, IMessageContext messageContext, CancellationToken cancellationToken)
        => queries.GetRolesAsync(cancellationToken);
}

internal sealed class GetSubjectAccessHandler(IamQueryService queries) : IQueryHandler<GetSubjectAccess, SubjectAccessDto>
{
    public Task<Either<Exception, SubjectAccessDto>> HandleAsync(GetSubjectAccess query, IMessageContext messageContext, CancellationToken cancellationToken)
        => queries.GetSubjectAccessAsync(Check.Null(query).Subject, cancellationToken);
}

internal sealed class GetAuditLogHandler(IamQueryService queries) : IQueryHandler<GetAuditLog, IReadOnlyList<AuditEntryDto>>
{
    public Task<Either<Exception, IReadOnlyList<AuditEntryDto>>> HandleAsync(GetAuditLog query, IMessageContext messageContext, CancellationToken cancellationToken)
        => queries.GetAuditLogAsync(query, cancellationToken);
}

/// <summary>The IAM message handlers registered by <c>AddNevoIam</c>.</summary>
internal static class IamHandlerTypes
{
    public static readonly Type[] Commands =
    [
        typeof(CreateRoleHandler), typeof(UpdateRolePermissionsHandler), typeof(ApplyRoleTemplateProposalHandler),
        typeof(DismissRoleTemplateProposalHandler), typeof(AssignRoleHandler), typeof(RevokeAssignmentHandler),
        typeof(GrantPermissionHandler), typeof(RevokeGrantHandler)
    ];

    public static readonly Type[] Queries = [typeof(GetCatalogHandler), typeof(GetRolesHandler), typeof(GetSubjectAccessHandler), typeof(GetAuditLogHandler)];
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Handling;

namespace NEvo.Iam.Features;

/// <summary>
/// The IAM management feature slices (architecture §7). Each command and query is one file under <c>Features/</c> holding the
/// message and the handler that implements the use case; the handlers share only small scoped guards
/// (<see cref="AntiEscalationGuard"/>, <see cref="CatalogPermissions"/>, <see cref="RolePermissionChange"/>,
/// <see cref="IamReadSide"/>).
/// </summary>
internal static class IamManagement
{
    /// <summary>The stored provenance of assignments and grants written by the management commands.</summary>
    public const string Provenance = "management";

    public static readonly Type[] CommandHandlers =
    [
        typeof(CreateRoleHandler), typeof(UpdateRolePermissionsHandler), typeof(ApplyRoleTemplateProposalHandler),
        typeof(DismissRoleTemplateProposalHandler), typeof(AssignRoleHandler), typeof(RevokeAssignmentHandler),
        typeof(GrantPermissionHandler), typeof(RevokeGrantHandler)
    ];

    public static readonly Type[] QueryHandlers = [typeof(GetCatalogHandler), typeof(GetRolesHandler), typeof(GetSubjectAccessHandler), typeof(GetAuditLogHandler)];

    /// <summary>
    /// Registers the shared guards and the handlers with the host's messaging (<c>AddCommands</c>, <c>AddQueries</c>); each
    /// command handler is also an IAM handler for startup validation (row 4).
    /// </summary>
    public static void Register(IServiceCollection services, IamRegistrationState state)
    {
        services.TryAddScoped<AntiEscalationGuard>();
        services.TryAddScoped<CatalogPermissions>();
        services.TryAddScoped<RolePermissionChange>();
        services.TryAddScoped<IamReadSide>();
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handler in CommandHandlers.Concat(QueryHandlers))
                o.Handlers.Add(handler);
        });
        foreach (var handler in CommandHandlers)
            state.Handlers.Add(handler);
    }
}

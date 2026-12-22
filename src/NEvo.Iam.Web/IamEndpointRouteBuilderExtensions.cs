using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Iam;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;

namespace Microsoft.AspNetCore.Routing;

public static class IamEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the IAM management API under <paramref name="prefix"/>. Every endpoint requires authentication and dispatches an IAM
    /// command or query through NEvo messaging, so the message's <c>[RequirePermission&lt;…&gt;]</c> applies. Queries also check
    /// their permission at the endpoint. Commands do not, so that a denied command reaches the message pipeline and is audited.
    /// Statuses are those of <c>NEvo.Messaging.Web</c>: 403, 404, otherwise 500; a command is never repeated here.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <c>AddNevoIam</c>, <c>AddCommands</c> or <c>AddQueries</c> was not called, so the API cannot be hosted.
    /// </exception>
    public static RouteGroupBuilder MapNevoIam(this IEndpointRouteBuilder endpoints, string prefix = "/iam")
    {
        Check.Null(endpoints);
        Check.Null(prefix);
        EnsureRegistered(endpoints.ServiceProvider);

        var group = endpoints.MapGroup(prefix);
        group.RequireAuthorization();

        MapCommands(group);
        MapQueries(group);
        return group;
    }

    private static void EnsureRegistered(IServiceProvider services)
    {
        // AddNevoIam brings the security audit, the persistence boundary and the handlers with their anti-escalation checks.
        if (services.GetService<IamRegistrationState>() is null)
            throw Missing("AddNevoIam");

        var registered = services.GetRequiredService<IServiceProviderIsService>();
        if (!registered.IsService(typeof(ICommandDispatcher)))
            throw Missing("AddCommands");
        if (!registered.IsService(typeof(IQueryDispatcher)))
            throw Missing("AddQueries");

        static InvalidOperationException Missing(string registration)
            => new($"MapNevoIam needs services.{registration}(...): call it before building the application.");
    }

    private static void MapCommands(RouteGroupBuilder group)
    {
        group.MapCommandEndpoint<CreateRole>("/roles");
        group.MapCommandEndpoint<UpdateRolePermissions>("/roles/permissions");
        group.MapCommandEndpoint<ApplyRoleTemplateProposal>("/role-template-proposals/apply");
        group.MapCommandEndpoint<DismissRoleTemplateProposal>("/role-template-proposals/dismiss");
        group.MapCommandEndpoint<AssignRole>("/assignments");
        group.MapCommandEndpoint<RevokeAssignment>("/assignments/revoke");
        group.MapCommandEndpoint<GrantPermission>("/grants");
        group.MapCommandEndpoint<RevokeGrant>("/grants/revoke");
    }

    // Not MapQueryEndpoint: binding a query message from the request would make its message id and creation time parameters.
    private static void MapQueries(RouteGroupBuilder group)
    {
        group.MapGet("/catalog", ([FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
                => Dispatch(queries, new GetCatalog(), cancellationToken))
            .RequirePermission<ReadCatalog>();

        group.MapGet("/roles", ([FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
                => Dispatch(queries, new GetRoles(), cancellationToken))
            .RequirePermission<ReadRoles>();

        // The subject is in the query string: a subject id may contain '/'.
        group.MapGet("/access", (string kind, string id, [FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
                => Dispatch(queries, new GetSubjectAccess(new SubjectRef(kind, id)), cancellationToken))
            .RequirePermission<ReadAccess>();

        group.MapGet("/audit", (DateTimeOffset? from, int take, [FromServices] IQueryDispatcher queries, CancellationToken cancellationToken)
                => Dispatch(queries, new GetAuditLog(from, take), cancellationToken))
            .RequirePermission<ReadAudit>();
    }

    private static async Task<IResult> Dispatch<TResult>(IQueryDispatcher queries, Query<TResult> query, CancellationToken cancellationToken)
        => (await queries.DispatchAsync(query, cancellationToken)).ToHttpResult();
}

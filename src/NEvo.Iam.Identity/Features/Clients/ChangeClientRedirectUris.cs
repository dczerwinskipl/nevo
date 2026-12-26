using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Clients;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>Replaces the redirect URIs of a client (<c>iam.clients.manage</c>).</summary>
[RequirePermission<ManageClients>]
public sealed record ChangeClientRedirectUris(string ClientId, IReadOnlyList<string> RedirectUris) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ChangeClientRedirectUrisHandler(
    IamClientWrites clients, AntiEscalationGuard guard, PrincipalGuard principals) : ICommandHandler<ChangeClientRedirectUris>
{
    internal const string Operation = "iam.clients.update-redirect-uris";

    public async Task<Either<Exception, Unit>> HandleAsync(ChangeClientRedirectUris message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageClients.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (ClientValidation.Uris(message.RedirectUris).Failed(out var uriError, out var redirects))
            return uriError;
        if (await principals.EnsureManageableAsync(PrincipalGuard.Service, message.ClientId, cancellationToken) is { } escalation)
            return escalation;

        await clients.UpdateRedirectUrisAsync(message.ClientId, redirects, cancellationToken);
        return Unit.Default;
    }
}

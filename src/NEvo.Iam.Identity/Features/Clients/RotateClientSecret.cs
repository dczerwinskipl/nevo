using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Clients;
using NEvo.Iam.Identity.Features;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>
/// Replaces the secret of a confidential client (<c>iam.clients.manage</c>); the old one stops working. The HTTP API generates the
/// secret and returns it once; an in-process caller generates its own. It is stored hashed and never logged or audited.
/// </summary>
[RequirePermission<ManageClients>]
public sealed record RotateClientSecret(string ClientId, string Secret) : Command
{
    /// <summary>Without the secret.</summary>
    public override string ToString() => $"{nameof(RotateClientSecret)} {{ ClientId = {ClientId} }}";
}

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RotateClientSecretHandler(
    IamClientWrites clients, AntiEscalationGuard guard, PrincipalGuard principals,
    OpenIddict.Abstractions.IOpenIddictApplicationManager applications) : ICommandHandler<RotateClientSecret>
{
    internal const string Operation = "iam.clients.rotate-secret";

    public async Task<Either<Exception, Unit>> HandleAsync(RotateClientSecret message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageClients.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (ClientValidation.Secret(message.Secret) is { } invalid)
            return invalid;
        if (await principals.EnsureManageableAsync(PrincipalGuard.Service, message.ClientId, cancellationToken) is { } escalation)
            return escalation;
        if (await applications.FindByClientIdAsync(message.ClientId, cancellationToken) is { } application
            && await applications.HasClientTypeAsync(application, OpenIddict.Abstractions.OpenIddictConstants.ClientTypes.Public, cancellationToken))
        {
            return IamValidation.Invalid($"Client '{message.ClientId}' is public: it has no secret.");
        }

        await clients.RotateSecretAsync(message.ClientId, message.Secret, cancellationToken);
        return Unit.Default;
    }
}

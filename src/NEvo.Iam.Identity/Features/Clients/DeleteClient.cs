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

/// <summary>Deletes a client with its authorizations and tokens (<c>iam.clients.manage</c>). Not the last administrator.</summary>
[RequirePermission<ManageClients>]
public sealed record DeleteClient(string ClientId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class DeleteClientHandler(IamClientWrites clients, AntiEscalationGuard guard, PrincipalGuard principals)
    : ICommandHandler<DeleteClient>
{
    internal const string Operation = "iam.clients.delete";

    public async Task<Either<Exception, Unit>> HandleAsync(DeleteClient message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageClients.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (await principals.EnsureManageableAsync(PrincipalGuard.Service, message.ClientId, cancellationToken) is { } escalation)
            return escalation;
        if ((await principals.EnsureNotLastAdministratorAsync(PrincipalGuard.Service, message.ClientId, cancellationToken)).Failed(out var refused, out _))
            return refused;

        await clients.DeleteAsync(message.ClientId, cancellationToken);
        return Unit.Default;
    }
}

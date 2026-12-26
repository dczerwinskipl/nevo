using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>Deactivates an account and revokes its sessions and tokens (<c>iam.accounts.manage</c>). Not the last administrator.</summary>
[RequirePermission<ManageAccounts>]
public sealed record DeactivateAccount(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class DeactivateAccountHandler(AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard, PrincipalGuard principals) : ICommandHandler<DeactivateAccount>
{
    internal const string Operation = "iam.accounts.deactivate";
    internal const string Action = "account.deactivated";

    public async Task<Either<Exception, Unit>> HandleAsync(DeactivateAccount message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        if ((await principals.EnsureNotLastAdministratorAsync(PrincipalGuard.User, user.Id, cancellationToken)).Failed(out var refused, out _))
            return refused;

        user.IsDeactivated = true;
        await accounts.RevokeAsync(user, cancellationToken);
        audit.Record(new AuditEvent(Action, AccountAccess.Target(user.Id)));
        return Unit.Default;
    }
}

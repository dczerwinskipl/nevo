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

/// <summary>Ends the sessions of an account and revokes its authorizations and refresh tokens (<c>iam.accounts.manage</c>).</summary>
[RequirePermission<ManageAccounts>]
public sealed record RevokeAccountSessions(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RevokeAccountSessionsHandler(AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard) : ICommandHandler<RevokeAccountSessions>
{
    internal const string Operation = "iam.accounts.revoke-sessions";
    internal const string Action = "account.sessions-revoked";

    public async Task<Either<Exception, Unit>> HandleAsync(RevokeAccountSessions message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        await accounts.RevokeAsync(user, cancellationToken);
        audit.Record(new AuditEvent(Action, AccountAccess.Target(user.Id)));
        return Unit.Default;
    }
}

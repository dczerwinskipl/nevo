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

/// <summary>Reactivates a deactivated account (<c>iam.accounts.manage</c>).</summary>
[RequirePermission<ManageAccounts>]
public sealed record ReactivateAccount(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ReactivateAccountHandler(AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard) : ICommandHandler<ReactivateAccount>
{
    internal const string Operation = "iam.accounts.reactivate";
    internal const string Action = "account.reactivated";

    public async Task<Either<Exception, Unit>> HandleAsync(ReactivateAccount message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        user.IsDeactivated = false;
        AccountAccess.Ensure(await accounts.Users.UpdateAsync(user));
        audit.Record(new AuditEvent(Action, AccountAccess.Target(user.Id)));
        return Unit.Default;
    }
}

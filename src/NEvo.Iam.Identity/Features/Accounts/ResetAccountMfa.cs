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

/// <summary>Removes the authenticator and recovery codes of an account and revokes its sessions and tokens (<c>iam.accounts.manage</c>). A privileged account must enroll again before it can sign in.</summary>
[RequirePermission<ManageAccounts>]
public sealed record ResetAccountMfa(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ResetAccountMfaHandler(AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard) : ICommandHandler<ResetAccountMfa>
{
    internal const string Operation = "iam.accounts.reset-mfa";
    internal const string Action = "account.mfa-reset";

    public async Task<Either<Exception, Unit>> HandleAsync(ResetAccountMfa message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        AccountAccess.Ensure(await accounts.Users.SetTwoFactorEnabledAsync(user, false));
        AccountAccess.Ensure(await accounts.Users.ResetAuthenticatorKeyAsync(user));
        await accounts.Users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
        await accounts.RevokeAsync(user, cancellationToken);
        audit.Record(new AuditEvent(Action, AccountAccess.Target(user.Id)));
        return Unit.Default;
    }
}

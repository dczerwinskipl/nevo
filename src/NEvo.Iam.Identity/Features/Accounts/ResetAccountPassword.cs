using Microsoft.AspNetCore.Identity;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Identity;

/// <summary>
/// Administrative password reset (<c>iam.accounts.manage</c>): the old password stops working, sessions and tokens are revoked, a
/// lockout ends, and a reset token is sent to the account's email address once the command committed. No password is ever set by
/// the actor. It needs an <c>IEmailSender&lt;IamUser&gt;</c>.
/// </summary>
[RequirePermission<ManageAccounts>]
public sealed record ResetAccountPassword(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ResetAccountPasswordHandler(
    AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard, IServiceProvider services,
    IExecutionScopeAccessor scopes, ITransactionContext transactions) : ICommandHandler<ResetAccountPassword>
{
    internal const string Operation = "iam.accounts.reset-password";
    internal const string Action = "account.password-reset-initiated";

    public async Task<Either<Exception, Unit>> HandleAsync(ResetAccountPassword message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        if (PasswordSetupDelivery.EnsureDeliverable(services, user) is { } undeliverable)
            return undeliverable;

        if (await accounts.Users.HasPasswordAsync(user))
            AccountAccess.Ensure(await accounts.Users.RemovePasswordAsync(user));
        AccountAccess.Ensure(await accounts.Users.SetLockoutEndDateAsync(user, null));
        AccountAccess.Ensure(await accounts.Users.ResetAccessFailedCountAsync(user));
        await accounts.RevokeAsync(user, cancellationToken);

        // Bound to the new security stamp.
        var token = await accounts.Users.GeneratePasswordResetTokenAsync(user);
        PasswordSetupDelivery.Schedule(scopes, transactions, user, token);
        audit.Record(new AuditEvent(Action, AccountAccess.Target(user.Id)));
        return Unit.Default;
    }
}

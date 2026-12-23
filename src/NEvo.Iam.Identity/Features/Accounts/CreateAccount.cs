using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Features;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Identity;

/// <summary>
/// Creates an account without a password (<c>iam.accounts.manage</c>) and, once committed, sends a password reset token to its email
/// address. The caller chooses the id (the <c>sub</c> of its tokens). An id that already has grants needs an actor who holds them.
/// It needs an <c>IEmailSender&lt;IamUser&gt;</c>.
/// </summary>
[RequirePermission<ManageAccounts>]
public sealed record CreateAccount(string AccountId, string UserName, string Email) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class CreateAccountHandler(
    AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard, PrincipalGuard principals, IServiceProvider services,
    IExecutionScopeAccessor scopes, ITransactionContext transactions) : ICommandHandler<CreateAccount>
{
    internal const string Operation = "iam.accounts.create";
    internal const string Action = "account.created";

    /// <summary>The key length of the Identity tables.</summary>
    private const int MaxIdLength = 128;

    public async Task<Either<Exception, Unit>> HandleAsync(CreateAccount message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        var id = message.AccountId;
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxIdLength || id != id.Trim() || id.Any(char.IsControl))
            return IamValidation.Invalid($"An account id must be 1–{MaxIdLength} characters, without surrounding spaces or control characters.");
        if (string.IsNullOrWhiteSpace(message.UserName) || message.UserName.Length > 256
            || string.IsNullOrWhiteSpace(message.Email) || message.Email.Length > 256 || !message.Email.Contains('@'))
        {
            return IamValidation.Invalid("An account needs a user name and an email address of at most 256 characters.");
        }

        if (await accounts.Users.FindByIdAsync(id) is not null)
            return IamValidation.Invalid($"Account '{id}' already exists.");
        // Grants may wait for an id that has no account yet; taking that id takes them over.
        if (await principals.EnsureManageableAsync(PrincipalGuard.User, id, cancellationToken) is { } escalation)
            return escalation;

        var user = new IamUser(message.UserName) { Id = id, Email = message.Email };
        if (PasswordSetupDelivery.EnsureDeliverable(services, user) is { } undeliverable)
            return undeliverable;

        var created = await accounts.Users.CreateAsync(user);
        if (!created.Succeeded)
            return IamValidation.Invalid(string.Join(" ", created.Errors.Select(e => e.Description)));

        PasswordSetupDelivery.Schedule(scopes, transactions, user, await accounts.Users.GeneratePasswordResetTokenAsync(user));
        audit.Record(new AuditEvent(Action, AccountAccess.Target(id)));
        return Unit.Default;
    }
}

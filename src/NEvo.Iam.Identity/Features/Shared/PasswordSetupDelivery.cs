using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Identity.Features;

/// <summary>
/// Sends the password reset token of an account a management command created or reset, through the host's
/// <c>IEmailSender&lt;IamUser&gt;</c>, only after the command's transaction committed. The token is never stored or logged here.
/// </summary>
internal sealed class PasswordSetupDelivery(IServiceScopeFactory scopes, ILogger<PasswordSetupDelivery> logger) : IExecutionLifecycleObserver
{
    private readonly IServiceScopeFactory _scopes = Check.Null(scopes);

    /// <summary>Whether a token can be delivered at all: without a sender an account would be left without a way in.</summary>
    public static Exception? EnsureDeliverable(IServiceProvider services, IamUser user)
    {
        if (services.GetService<IEmailSender<IamUser>>() is null)
            return IamValidation.Invalid("No IEmailSender<IamUser> is registered, so no password reset can be delivered.");
        return string.IsNullOrEmpty(user.Email) ? IamValidation.Invalid($"Account '{user.Id}' has no email address.") : null;
    }

    public static void Schedule(IExecutionScopeAccessor accessor, ITransactionContext transactions, IamUser user, string token)
    {
        var scope = accessor.Current ?? throw new InvalidOperationException("A password setup needs an execution scope.");
        var transaction = transactions.CurrentTransaction
                          ?? throw new InvalidOperationException("A password setup needs a transaction.");
        scope.Root.Items.GetOrAdd(() => new Pending()).Deliveries.Enqueue(new(transaction, user, token));
    }

    public async ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
    {
        if (!completed.Root.Items.TryGet<Pending>(out var pending))
            return;

        while (pending.Deliveries.TryDequeue(out var delivery))
        {
            // A rolled back command, or a replaced attempt of it, delivers nothing.
            if (delivery.Transaction.State != TransactionCompletionState.Committed)
                continue;

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IEmailSender<IamUser>>()
                    .SendPasswordResetCodeAsync(delivery.User, delivery.User.Email!, delivery.Token);
            }
            catch (Exception exception)
            {
                // The account change committed; the reset can be requested again.
                logger.LogError(exception, "Sending a password reset to account {UserId} failed.", delivery.User.Id);
            }
        }
    }

    private sealed record Delivery(ITransactionBoundary Transaction, IamUser User, string Token);

    private sealed class Pending
    {
        public System.Collections.Concurrent.ConcurrentQueue<Delivery> Deliveries { get; } = new();
    }
}

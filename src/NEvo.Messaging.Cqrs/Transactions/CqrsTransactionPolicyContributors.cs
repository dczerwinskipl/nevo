using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Cqrs;

/// <summary>
/// Base for the CQRS category-default contributors. <see cref="TransactionalMessagingOptions"/> is optional so the
/// contributor stays harmless (and resolvable) when <c>AddTransactionalMessaging()</c> is not used. The attached
/// <see cref="CqrsTransactionPolicyOptions"/> are read on every call, so <c>ConfigureCqrs</c> order does not matter.
/// </summary>
internal abstract class CqrsTransactionPolicyContributor(TransactionalMessagingOptions? options) : IMessageTransactionPolicyContributor
{
    private static readonly CqrsTransactionPolicyOptions Defaults = new();

    public bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? eventExecutionMode, out TransactionPolicy policy)
    {
        if (message is null || !Matches(message))
        {
            policy = null!;
            return false;
        }

        policy = new TransactionPolicy(GetPropagation(CurrentOptions));
        return true;
    }

    protected abstract bool Matches(IMessage message);

    protected abstract TransactionPropagation GetPropagation(CqrsTransactionPolicyOptions cqrsOptions);

    private CqrsTransactionPolicyOptions CurrentOptions
        => options is not null && options.TryGetExtension<CqrsTransactionPolicyOptions>(out var configured) ? configured : Defaults;
}

/// <summary><see cref="Command"/> defaults to <see cref="TransactionPropagation.Required"/>.</summary>
internal sealed class CommandTransactionPolicyContributor(TransactionalMessagingOptions? options = null)
    : CqrsTransactionPolicyContributor(options)
{
    protected override bool Matches(IMessage message) => message is Command;

    protected override TransactionPropagation GetPropagation(CqrsTransactionPolicyOptions cqrsOptions) => cqrsOptions.DefaultCommandPropagation;
}

/// <summary><see cref="IQuery"/> defaults to <see cref="TransactionPropagation.Supports"/>.</summary>
internal sealed class QueryTransactionPolicyContributor(TransactionalMessagingOptions? options = null)
    : CqrsTransactionPolicyContributor(options)
{
    protected override bool Matches(IMessage message) => message is IQuery;

    protected override TransactionPropagation GetPropagation(CqrsTransactionPolicyOptions cqrsOptions) => cqrsOptions.DefaultQueryPropagation;
}

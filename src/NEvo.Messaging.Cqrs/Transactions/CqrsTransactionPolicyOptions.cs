using NEvo.Core;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Cqrs;

/// <summary>
/// CQRS category defaults for transactional messaging. Attached to <see cref="TransactionalMessagingOptions"/> as an
/// extension via <see cref="TransactionalMessagingOptionsCqrsExtensions.ConfigureCqrs"/>; when it is never attached the
/// defaults below apply.
/// </summary>
public sealed class CqrsTransactionPolicyOptions
{
    public TransactionPropagation DefaultCommandPropagation { get; set; } = TransactionPropagation.Required;
    public TransactionPropagation DefaultQueryPropagation { get; set; } = TransactionPropagation.Supports;
}

public static class TransactionalMessagingOptionsCqrsExtensions
{
    /// <summary>
    /// Configures CQRS default transaction policies by mutating the <see cref="CqrsTransactionPolicyOptions"/> attached via
    /// <see cref="TransactionalMessagingOptions.GetOrAddExtension{TOptions}"/>.
    /// </summary>
    public static TransactionalMessagingOptions ConfigureCqrs(
        this TransactionalMessagingOptions options,
        Action<CqrsTransactionPolicyOptions> configure)
    {
        Check.Null(options);
        Check.Null(configure);

        configure(options.GetOrAddExtension<CqrsTransactionPolicyOptions>());
        return options;
    }
}

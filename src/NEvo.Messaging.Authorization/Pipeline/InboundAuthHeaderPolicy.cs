using LanguageExt;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Authorization;

/// <summary>With authorization installed, any reserved header on an inbound message rejects it (delegated identity is never accepted).</summary>
internal sealed class RejectDelegationInboundHeaderPolicy : IInboundHeaderPolicy
{
    public Either<Exception, Unit> Admit(IReadOnlyList<string> removedReservedKeys, IMessageContext context)
        => removedReservedKeys.Any(ReservedHeaders.IsReserved)
            ? new DelegationRejectedException()
            : Unit.Default;
}

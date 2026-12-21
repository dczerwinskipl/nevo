namespace NEvo.Messaging.Context;

/// <summary>
/// Decides whether an inbound message whose reserved headers were stripped may be processed.
/// The default registration admits everything.
/// </summary>
public interface IInboundHeaderPolicy
{
    Either<Exception, Unit> Admit(IReadOnlyList<string> removedReservedKeys, IMessageContext context);
}

internal sealed class AdmitAllInboundHeaderPolicy : IInboundHeaderPolicy
{
    public Either<Exception, Unit> Admit(IReadOnlyList<string> removedReservedKeys, IMessageContext context)
        => Unit.Default;
}

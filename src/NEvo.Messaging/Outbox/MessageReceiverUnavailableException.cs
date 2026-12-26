using NEvo.Core;

namespace NEvo.Messaging.Outbox;

/// <summary>
/// There is no usable answer, so the same message may be sent again. In every case the receiver may still have handled it.
/// It is always a transient failure, whatever caused it.
/// </summary>
/// <param name="receiver">Name of the receiver that did not answer.</param>
/// <param name="reached">False when the way to the receiver seems broken. It only decides whether the outbox may pause the receiver.</param>
/// <param name="innerException">The former error.</param>
public class MessageReceiverUnavailableException(string receiver, bool reached, Exception innerException)
    : Exception($"Receiver '{receiver}' gave no usable answer.", innerException)
{
    public string Receiver { get; } = Check.NullOrEmpty(receiver);

    public bool Reached { get; } = reached;
}

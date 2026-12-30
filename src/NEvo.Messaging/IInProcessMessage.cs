namespace NEvo.Messaging;

/// <summary>
/// A message that lives only in the host and the transaction of its publisher. The pipeline handles its events
/// sequentially, stops at the first failing handler, joins the publisher's transaction, skips the inbox, gives handlers the
/// content and refuses to put the message into an envelope or take it out of one.
/// </summary>
internal interface IInProcessMessage : IMessage
{
    /// <summary>What the handlers get, and whose type names the message in telemetry.</summary>
    object Content { get; }
}

internal static class InProcessMessage
{
    public static object ContentOf(IMessage message) => message is IInProcessMessage inProcess ? inProcess.Content : message;

    public static Type TypeOf(IMessage message) => ContentOf(message).GetType();
}

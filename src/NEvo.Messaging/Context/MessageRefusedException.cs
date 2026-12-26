using NEvo.Core;

namespace NEvo.Messaging.Context;

/// <summary>
/// An expected business "no" of a handler. NEvo.Messaging.Web maps exactly this type (and subclasses) to 409 and sends
/// <see cref="Code"/> and the message with it. Over REST only these two survive, so callers compare the code, not a derived type.
/// </summary>
public class MessageRefusedException(string code, string message) : Exception(message)
{
    /// <summary>Stable identifier of the refusal, for example <c>room.not-available</c>.</summary>
    public string Code { get; } = Check.NullOrEmpty(code);
}

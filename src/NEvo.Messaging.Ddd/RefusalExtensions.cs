using NEvo.Ddd;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Ddd;

/// <summary>Turns a business "no" of the domain into the error of a message.</summary>
public static class RefusalExtensions
{
    /// <summary>The refusal as an error of a message: 409 over HTTP, with the same code and message.</summary>
    public static Exception ToException(this Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return new MessageRefusedException(refusal.Code, refusal.Message);
    }
}

using LanguageExt;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Operations;

/// <summary>
/// A message that its caller may send again because they did not learn the result. It is carried out at most once for each caller and id.
/// The caller makes the id: a UUID of version 7, whose time says how old the operation is.
/// </summary>
public interface IRepeatableMessage : IMessage
{
    Guid OperationId { get; }
}

public sealed class OperationOptions
{
    /// <summary>How long an operation is remembered. An older id is refused, never carried out.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>Who sends the message, as a stable key. Asked after the permission was judged.</summary>
public interface IOperationCaller
{
    Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context);
}

/// <summary>Where operations are remembered. It works in the transaction that is open.</summary>
public interface IOperationStore
{
    /// <summary>None: it is new, and is remembered with the open transaction. Some: what is remembered. Waits while the same one runs elsewhere.</summary>
    Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken);

    Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken);

    /// <summary>Removes some that ended before <paramref name="before"/>, and says how many.</summary>
    Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken);
}

public sealed record OperationKey(string Caller, Guid OperationId);

/// <param name="Code">The code of a final refusal; null when it was done.</param>
/// <param name="Result">The result of the handler as JSON; null for a command without one.</param>
public sealed record OperationEntry(
    OperationKey Key,
    string Fingerprint,
    DateTimeOffset ExpiresAt,
    string? Code = null,
    string? Detail = null,
    string? Result = null);

/// <summary>A message whose form is wrong, so that it cannot be judged. 400 over HTTP.</summary>
public class MalformedMessageException(string code, string message) : Exception(message)
{
    public string Code { get; } = Check.NullOrEmpty(code);
}

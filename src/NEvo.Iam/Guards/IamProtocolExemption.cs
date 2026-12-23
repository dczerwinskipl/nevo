using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Audit.EntityFramework;

namespace NEvo.Iam.Guards;

/// <summary>Entity-type annotations read by the protocol exemption.</summary>
internal static class IamModelAnnotations
{
    /// <summary>
    /// Runtime protocol state (OpenIddict tokens and authorizations) that may be saved inside an
    /// <see cref="IamProtocolScope"/> without an IAM operation.
    /// </summary>
    public const string ProtocolState = "NEvo:Iam:ProtocolState";
}

/// <summary>
/// The IAM protocol rules as one NEvo.Audit.EntityFramework write exemption (admission row 7, <c>AllowOutsideOperation</c>); it
/// replaces the former separate command guard and the protocol-scope exception of the save guard, so one admission decision
/// covers both rule sets. It is consulted last: it can only lift row 8 (a write outside an audited operation).
/// <list type="bullet">
/// <item><see cref="AllowsSave"/> holds only inside an <see cref="IamProtocolScope"/> and only when every pending entry is an
/// entity type annotated as protocol state (issuance, redemption, rotation).</item>
/// <item><see cref="AllowsCommand"/> holds only for <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> inside an active, unused
/// <see cref="IamProtocolOperation"/> that the command matches, and consumes its single-use permit. The matching is the leading
/// tag and stays fail-closed (decision 90bf2fef): a tagged <c>ExecuteUpdate</c> on SQLite is not admitted.</item>
/// </list>
/// Everything else under the protocol scope is rejected before SQL by row 8.
/// </summary>
internal sealed class IamProtocolExemption : IAuditWriteExemption
{
    public bool AllowsSave(AuditSaveRequest request)
        => request.Context is IamDbContext { IsReadOnly: false }
           && IamProtocolScope.IsActive
           && request.Changes.Count > 0
           && request.Changes.All(entry => entry.Metadata.FindAnnotation(IamModelAnnotations.ProtocolState)?.Value is true);

    public bool AllowsCommand(AuditCommandRequest request)
        => request.Context is IamDbContext { IsReadOnly: false }
           && IamProtocolScope.IsActive
           && request.Source is CommandSource.ExecuteUpdate or CommandSource.ExecuteDelete
           && IamProtocolOperation.TryConsume(request.Command.CommandText);
}

/// <summary>
/// Exempt runtime protocol state (an <see cref="AsyncLocal{T}"/> flag). Inside it, <c>SaveChanges</c> may write only entity
/// types annotated as protocol state; bulk DML additionally needs an <see cref="IamProtocolOperation"/>.
/// </summary>
internal static class IamProtocolScope
{
    private static readonly AsyncLocal<bool> Active = new();

    public static bool IsActive => Active.Value;

    public static IDisposable Begin()
    {
        var previous = Active.Value;
        Active.Value = true;
        return new Restore(() => Active.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                restore();
        }
    }
}

/// <summary>
/// One supported protocol bulk operation, bound to its target: permits exactly one command execution whose text starts
/// with the constant tag <c>nevo-iam:protocol:&lt;operation&gt;:&lt;table&gt;</c> (rendered by EF as a leading SQL comment).
/// </summary>
internal sealed class IamProtocolOperation : IDisposable
{
    private static readonly AsyncLocal<IamProtocolOperation?> Current = new();

    private readonly IamProtocolOperation? _previous;
    private int _used;
    private int _disposed;

    private IamProtocolOperation(string operation, string table)
    {
        Tag = TagFor(operation, table);
        _previous = Current.Value;
    }

    /// <summary>The tag the store method passes to <c>TagWith</c>.</summary>
    public string Tag { get; }

    public static string TagFor(string operation, string table) => $"nevo-iam:protocol:{operation}:{table}";

    public static IamProtocolOperation Begin(string operation, string table)
    {
        var permit = new IamProtocolOperation(operation, table);
        Current.Value = permit;
        return permit;
    }

    internal static bool TryConsume(string commandText)
    {
        if (Current.Value is not { } permit || Volatile.Read(ref permit._disposed) != 0)
            return false;

        var prefix = "-- " + permit.Tag;
        if (!commandText.StartsWith(prefix, StringComparison.Ordinal)
            || commandText.Length == prefix.Length
            || commandText[prefix.Length] is not ('\r' or '\n'))
            return false;

        return Interlocked.Exchange(ref permit._used, 1) == 0;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && ReferenceEquals(Current.Value, this))
            Current.Value = _previous;
    }
}

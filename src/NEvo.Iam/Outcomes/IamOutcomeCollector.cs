using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Operations;

namespace NEvo.Iam.Outcomes;

/// <summary>A message boundary (stage 350) or the root: holds the attempts of that boundary.</summary>
internal sealed class IamBoundaryNode
{
    private readonly List<IamAttemptNode> _attempts = [];

    public IamBoundaryNode(IamAttemptNode? parent) => Parent = parent;

    public IamAttemptNode? Parent { get; }

    public IReadOnlyList<IamAttemptNode> Attempts
    {
        get { lock (_attempts) { return [.. _attempts]; } }
    }

    public IamAttemptNode StartAttempt()
    {
        var attempt = new IamAttemptNode(this);
        lock (_attempts) { _attempts.Add(attempt); }
        return attempt;
    }

    /// <summary>The current attempt, started implicitly when no attempt stage ran (no stage 410 for this chain).</summary>
    public IamAttemptNode CurrentAttempt()
    {
        lock (_attempts)
        {
            if (_attempts.Count > 0)
                return _attempts[^1];
        }

        return StartAttempt();
    }
}

/// <summary>One execution of a message boundary. Thread-safe: parallel siblings attach concurrently.</summary>
internal sealed class IamAttemptNode(IamBoundaryNode boundary)
{
    private readonly List<IamOperationEntry> _entries = [];
    private readonly List<IamBoundaryNode> _children = [];

    public IamBoundaryNode Boundary { get; } = boundary;

    /// <summary>The coordinator transaction that stage 500 opened (or joined) for this attempt; null without one.</summary>
    public IEfTransaction? BoundaryTransaction { get; set; }

    public IReadOnlyList<IamOperationEntry> Entries
    {
        get { lock (_entries) { return [.. _entries]; } }
    }

    public IReadOnlyList<IamBoundaryNode> Children
    {
        get { lock (_children) { return [.. _children]; } }
    }

    public void Attach(IamOperationEntry entry)
    {
        lock (_entries) { _entries.Add(entry); }
    }

    public IamBoundaryNode AddChild()
    {
        var child = new IamBoundaryNode(this);
        lock (_children) { _children.Add(child); }
        return child;
    }
}

/// <summary>
/// The outcome tree of one owning boundary. Its position flows through an <see cref="AsyncLocal{T}"/> node stack, so child
/// contexts, awaited calls and tasks see the node they were started under.
/// </summary>
internal static class IamOutcomeCollector
{
    private static readonly AsyncLocal<Position?> Current = new();

    /// <summary>The boundary node or attempt node of the calling flow; null when no owner exists.</summary>
    public static Position? Position => Current.Value;

    /// <summary>
    /// Opens a message-boundary node under the current attempt. When the stack is empty the caller becomes the owner of a
    /// new root.
    /// </summary>
    public static IamBoundaryNode EnterBoundary(out bool owner)
    {
        var position = Current.Value;
        owner = position is null;
        var parentAttempt = position switch
        {
            null => new IamBoundaryNode(null).StartAttempt(),
            { Attempt: { } attempt } => attempt,
            { Boundary: var boundary } => boundary.CurrentAttempt()
        };

        var node = parentAttempt.AddChild();
        Current.Value = new Position(node, null);
        return node;
    }

    /// <summary>Starts a new attempt of the innermost boundary (stage 410); null without a boundary.</summary>
    public static IamAttemptNode? StartAttempt()
    {
        if (Current.Value is not { } position)
            return null;

        var attempt = position.Boundary.StartAttempt();
        Current.Value = new Position(position.Boundary, attempt);
        return attempt;
    }

    /// <summary>The attempt node new entries attach to; null when no owner exists.</summary>
    public static IamAttemptNode? CurrentAttempt()
        => Current.Value switch
        {
            null => null,
            { Attempt: { } attempt } => attempt,
            { Boundary: var boundary } => boundary.CurrentAttempt()
        };

    /// <summary>Hides the tree in the calling flow (failure writer: never classified, no recursion).</summary>
    public static void Clear() => Current.Value = null;
}

internal sealed record Position(IamBoundaryNode Boundary, IamAttemptNode? Attempt);

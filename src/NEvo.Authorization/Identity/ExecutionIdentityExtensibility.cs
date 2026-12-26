using NEvo.Core;

namespace NEvo.Authorization.Extensibility;

public interface IExecutionIdentitySource
{
    /// <summary>Lower value = asked first.</summary>
    int Priority { get; }

    Option<ExecutionIdentity> TryGetIdentity();
}

public interface IExecutionIdentityAccessor
{
    Option<ExecutionIdentity> Identity { get; }
}

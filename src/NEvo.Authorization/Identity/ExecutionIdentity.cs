using System.Security.Claims;
using System.Text.Json.Serialization;

namespace NEvo.Authorization;

/// <summary>The trusted identity of an execution: the actor and, optionally, the subject acted for.</summary>
public sealed record ExecutionIdentity(Principal Actor, Option<Principal> Subject)
{
    public Principal Effective => Subject.IfNone(Actor);

    /// <summary>In-memory only; never serialized or propagated.</summary>
    [JsonIgnore]
    public ClaimsPrincipal? ActorClaims { get; init; }

    public static ExecutionIdentity For(Principal actor, ClaimsPrincipal? claims = null)
        => new(actor, Option<Principal>.None) { ActorClaims = claims };

    public static ExecutionIdentity System(string jobName)
        => For(new Principal(PrincipalKind.System, jobName));
}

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

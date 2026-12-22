using LanguageExt;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Authorization.Extensibility;

namespace NEvo.Web.Authorization;

/// <summary>Resolves the execution identity from <c>HttpContext.User</c>. The claims are attached in memory only.</summary>
internal sealed class HttpExecutionIdentitySource(IHttpContextAccessor accessor, IOptions<HttpIdentityOptions> options) : IExecutionIdentitySource
{
    private readonly IHttpContextAccessor _accessor = Check.Null(accessor);
    private readonly HttpIdentityOptions _options = Check.Null(options).Value;

    public int Priority => 300;

    public Option<ExecutionIdentity> TryGetIdentity()
    {
        var user = _accessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return Option<ExecutionIdentity>.None;

        var subject = Value(user, _options.SubjectClaimType);
        var clientId = Value(user, _options.ClientIdClaimType);

        PrincipalKind kind;
        string id;

        var declaredKind = Value(user, _options.PrincipalKindClaimType);
        if (declaredKind is not null && TryParseKind(declaredKind, out kind))
        {
            var declaredId = subject ?? clientId;
            if (declaredId is null)
                return Option<ExecutionIdentity>.None;
            id = declaredId;
        }
        else if (clientId is not null && (subject is null || string.Equals(subject, clientId, StringComparison.Ordinal)))
        {
            kind = PrincipalKind.Service;
            id = clientId;
        }
        else if (subject is not null)
        {
            kind = PrincipalKind.User;
            id = subject;
        }
        else
        {
            return Option<ExecutionIdentity>.None;
        }

        return ExecutionIdentity.For(new Principal(kind, id), user);
    }

    private static string? Value(System.Security.Claims.ClaimsPrincipal user, string claimType)
    {
        var value = user.FindFirst(claimType)?.Value;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool TryParseKind(string value, out PrincipalKind kind)
    {
        // Only user and service tokens may come from HTTP; "system" is trusted code only.
        switch (value)
        {
            case "user":
                kind = PrincipalKind.User;
                return true;
            case "service":
                kind = PrincipalKind.Service;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}

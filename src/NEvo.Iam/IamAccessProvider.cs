using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam;

/// <summary>
/// The access provider backed by the IAM store (<c>Grants | SubjectResolution</c>). It reads through its own read-only
/// <see cref="IamDbContext"/> instance from <see cref="IDbContextFactory{TContext}"/>: no tracking, never written and not enlisted in
/// any coordinator transaction, so resolving access inside a business-store transaction never causes cross-store enlistment (§3a).
/// It looks up by both subject columns and returns raw roles, assignments and direct grants for the framework's
/// <see cref="GrantNormalizer"/>. A store failure is a <c>Left</c>, never an empty <c>Right</c>.
/// <para>
/// IAM management permissions are withheld from an identity that did not prove MFA (§7f). <c>UseNevoIam()</c> is the only way to
/// register the provider.
/// </para>
/// </summary>
public sealed class IamAccessProvider : IAccessProvider
{
    private readonly IDbContextFactory<IamDbContext> _contexts;
    private readonly IamDefinitions _definitions;
    private readonly IamMfaRule _mfa;
    private readonly ILogger<IamAccessProvider>? _logger;

    internal IamAccessProvider(
        IDbContextFactory<IamDbContext> contexts, IamDefinitions definitions, IamMfaRule mfa, ILogger<IamAccessProvider>? logger)
    {
        _contexts = Check.Null(contexts);
        _definitions = Check.Null(definitions);
        _mfa = Check.Null(mfa);
        _logger = logger;
    }

    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants | AccessProviderCapabilities.SubjectResolution;

    public async Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        try
        {
            Check.Null(request);
            var subject = request.Identity.Effective;
            var kind = SubjectKinds.Of(subject.Kind);

            await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

            var source = (await IamEffectiveAccess.ReadSubjectAsync(db, kind, subject.Id, cancellationToken)).Source;
            if (_mfa.AllowsManagement(request.Identity))
                return source;

            var filtered = IamEffectiveAccess.WithoutManagement(source, _definitions);
            if (!ReferenceEquals(filtered, source))
                _logger?.LogInformation("IAM management access of {Principal} was withheld: the identity has no MFA.", subject.ToKey());
            return filtered;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

/// <summary>The canonical lowercase subject kind stored in <c>SubjectKind</c> (architecture §1a).</summary>
internal static class SubjectKinds
{
    public static string Of(PrincipalKind kind) => kind switch
    {
        PrincipalKind.User => "user",
        PrincipalKind.Service => "service",
        _ => "system"
    };
}

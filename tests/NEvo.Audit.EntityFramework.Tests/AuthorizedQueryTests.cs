using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Authorization.Extensibility;

namespace NEvo.Audit.EntityFramework.Tests;

public sealed class ReadAudit : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("audit.read", "Read the audit trail").InGroup("audit");
}

public sealed class GrantAuditRead : IAccessProvider
{
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource(
            [], [], request.Identity.Actor.Id == "auditor" ? [new Grant(ReadAudit.Descriptor.Id, new Dictionary<string, ScopeConstraint>())] : [], "audit-test"));
}

/// <summary>A12: the audit table is an ordinary EF source for the authorized query pipeline (no binding, a plain permission).</summary>
public sealed class AuthorizedQueryTests
{
    [Fact]
    public async Task AuthorizedQuery_OverTheAuditRecords_ReturnsTheRowsOfAGrantedCaller_AndNothingWithoutTheGrant()
    {
        var access = new GrantAuditRead();
        var host = new ConfigHost();
        host.Services.AddSingleton<IAccessProvider>(access);
        host.Services.AddNevoAuthorization(b => b.AddPermission<ReadAudit>().AddEntityFrameworkQueries());
        await using var _ = host.WithAudit(log => log.RequireAuditedOperation()).Build();

        await using (var scope = host.Scope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
            foreach (var action in new[] { "a.one", "a.two" })
            {
                (await executor.ExecuteAsync<IAuditLog, Unit>("op", (log, _) =>
                {
                    log.Record(new AuditEvent(action));
                    return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
                })).Should().BeRight();
            }
        }

        var frames = host.Provider.GetRequiredService<IExecutionIdentityScope>();
        using var frame = frames.Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "auditor")));
        await using var reader = host.Scope();
        var db = reader.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var authorizer = reader.ServiceProvider.GetRequiredService<IAuthorizer>();

        var query = authorizer.For<ReadAudit>().Query(db.AuditRecords());
        var rows = (await query.ToListAsync(default)).LeftOrNull() is { } error ? throw error : (await query.ToListAsync(default)).IfLeft(_ => []);
        rows.Select(r => r.Action).Should().BeEquivalentTo("a.one", "a.two");

        using var outsider = frames.Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "outsider")));
        await using var denied = host.Scope();
        var deniedAuthorizer = denied.ServiceProvider.GetRequiredService<IAuthorizer>();
        var deniedResult = await deniedAuthorizer.For<ReadAudit>().Query(denied.ServiceProvider.GetRequiredService<ConfigDbContext>().AuditRecords()).ToListAsync(default);
        deniedResult.Match(Right: r => r.Count, Left: _ => 0).Should().Be(0);
    }
}

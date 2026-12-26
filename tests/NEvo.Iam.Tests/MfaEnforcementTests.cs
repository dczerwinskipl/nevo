using System.Security.Claims;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

/// <summary>H17 and H18 (architecture §7f): IAM management access needs MFA.</summary>
public sealed class MfaEnforcementTests
{
    private const string Root = "user:root";
    private const string MappedClaim = "http://schemas.microsoft.com/claims/authnmethodsreferences";

    private static readonly Principal Alice = new(PrincipalKind.User, "alice");
    private static readonly Principal Bob = new(PrincipalKind.User, "bob");
    private static readonly Principal Worker = new(PrincipalKind.Service, "worker");
    private static readonly Principal Job = new(PrincipalKind.System, "job");

    private static ClaimsIdentity Authenticated(params (string Type, string Value)[] claims)
        => new(claims.Select(c => new Claim(c.Type, c.Value)), "test");

    private static ClaimsIdentity Mfa => Authenticated(("amr", "mfa"));

    private static ClaimsIdentity PasswordOnly => Authenticated(("amr", "pwd"));

    private static ExecutionIdentity User(Principal actor, params ClaimsIdentity[] identities)
        => ExecutionIdentity.For(actor, new ClaimsPrincipal(identities));

    private static ExecutionIdentity Delegated(Principal actor, Principal subject, ClaimsIdentity? claims = null)
        => new(actor, subject) { ActorClaims = claims is null ? null : new ClaimsPrincipal(claims) };

    private static readonly Dictionary<string, (ExecutionIdentity Identity, bool Manages)> Rows = new()
    {
        ["user with amr=mfa"] = (User(Alice, Mfa), true),
        ["user with the mapped claim name"] = (User(Alice, Authenticated((MappedClaim, "mfa"))), true),
        ["user with amr=pwd and mfa"] = (User(Alice, Authenticated(("amr", "pwd"), ("amr", "mfa"))), true),
        ["user with amr=pwd"] = (User(Alice, PasswordOnly), false),
        ["user with acr=mfa only"] = (User(Alice, Authenticated(("acr", "mfa"))), false),
        ["user without claims"] = (ExecutionIdentity.For(Alice), false),
        ["user with an unauthenticated mfa identity only"] = (User(Alice, new ClaimsIdentity([new Claim("amr", "mfa")])), false),
        ["user acting for itself"] = (Delegated(Alice, Alice, Mfa), true),
        ["user delegated to another user"] = (Delegated(Bob, Alice, Mfa), false),
        ["service delegated to a user"] = (Delegated(Worker, Alice, Mfa), false),
        ["user with mfa delegated to a service"] = (Delegated(Bob, Worker, Mfa), true),
        ["user without mfa delegated to a service"] = (Delegated(Bob, Worker, PasswordOnly), false),
        ["user with mfa delegated to system"] = (Delegated(Bob, Job, Mfa), true),
        ["user without claims delegated to system"] = (Delegated(Bob, Job), false),
        ["service"] = (ExecutionIdentity.For(Worker), true),
        ["system"] = (ExecutionIdentity.For(Job), true),
        ["merged: without then with mfa"] = (User(Alice, PasswordOnly, Mfa), false),
        ["merged: with then without mfa"] = (User(Alice, Mfa, PasswordOnly), false),
        ["merged: both with mfa"] = (User(Alice, Mfa, Mfa), true),
        ["merged: mfa and unauthenticated"] = (User(Alice, Mfa, new ClaimsIdentity()), true)
    };

    public static IEnumerable<object[]> RowNames => Rows.Keys.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(RowNames))]
    public async Task H17_ManagementNeedsProvedMfa_AndBusinessPermissionsStay(string row)
    {
        var (identity, manages) = Rows[row];
        await using var host = await StartedAsync();
        await GrantAsync(host, identity.Effective.ToKey());

        var command = await Dispatch(host, identity, new CreateRole("h17", "H17", []));
        var query = await Query(host, identity, new GetRoles());

        if (manages)
        {
            command.IsRight.Should().BeTrue(command.Match(_ => "", e => e.ToString()));
            query.IsRight.Should().BeTrue();
        }
        else
        {
            command.Match(_ => null, e => e).Should().BeOfType<PermissionDeniedException>();
            query.Match(_ => null, e => e).Should().BeOfType<PermissionDeniedException>();
            host.Failures().Should().ContainSingle(a => a.Outcome == AuditOutcome.Denied);
            host.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Information && e.Message.Contains("no MFA"));
        }

        (await BusinessGrants(host, identity)).Should().NotBeEmpty("business permissions are not affected");
    }

    [Fact]
    public async Task H17_StoredAccessStillShowsTheWithheldManagementPermissions()
    {
        await using var host = await StartedAsync();
        await GrantAsync(host, "user:alice");
        (await Query(host, ExecutionIdentity.For(Alice), new GetRoles())).IsLeft.Should().BeTrue();

        var seen = (await host.Query(Root, new GetSubjectAccess(new SubjectRef("user", "alice")))).Match(a => a, e => throw e);

        seen.EffectiveGrants.Select(g => g.Permission).Should().Contain(["iam.roles.manage", "iam.roles.read", "invoices.archive"]);
        var stored = host.Host.Read(db => IamEffectiveAccess.ReadSubjectAsync(db, "user", "alice", default).GetAwaiter().GetResult());
        stored.Source.DirectGrants.Select(g => g.Permission.Value).Should().Contain("iam.roles.manage", "the account still counts as privileged");
    }

    [Fact]
    public async Task H17_ARolesManagementPermissionsAreWithheldToo()
    {
        await using var host = await StartedAsync();

        // The bootstrapped administrator holds management access through a role.
        (await Query(host, ExecutionIdentity.For(Principal.ParseKey(Root)), new GetRoles())).IsLeft.Should().BeTrue();
        (await Query(host, MfaIdentity.For(Root), new GetRoles())).IsRight.Should().BeTrue();
    }

    [Fact]
    public async Task H17_DevelopmentNeedsNoMfa()
    {
        await using var host = await StartedAsync(Environments.Development);
        await GrantAsync(host, "user:alice");

        (await Query(host, ExecutionIdentity.For(Alice), new GetRoles())).IsRight.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Production")]
    [InlineData("Testing")]
    public async Task H18_WithoutADevelopmentEnvironmentTheHostCountsAsProduction(string? environment)
    {
        await using var host = await StartedAsync(environment);
        await GrantAsync(host, "user:alice");

        host.Host.ValidateOnStart();
        (await Query(host, ExecutionIdentity.For(Alice), new GetRoles())).IsLeft.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task H18_AManagementPermissionWithAnotherProviderStopsStartup(bool custom)
    {
        await using var host = new IamTestHost().WithMessaging();
        host.Services.AddNevoAuthorization(a =>
        {
            a.AddPermission<ReadCatalog>();
            if (custom)
                a.UseAccessProvider<CustomProvider>();
            else
                a.UseLocalRoles(_ => { });
        });
        host.WithIam().Build();

        host.Invoking(h => h.ValidateOnStart()).Should().Throw<AuthorizationConfigurationException>()
            .WithMessage("*iam.catalog.read*UseNevoIam()*");
    }

    [Fact]
    public async Task H18_WithoutManagementPermissionsAnotherProviderStarts()
    {
        await using var host = new IamTestHost().WithMessaging();
        host.Services.AddNevoAuthorization(a => a.AddPermission<Archive>().UseLocalRoles(_ => { }));
        host.WithIam().Build();

        host.Invoking(h => h.ValidateOnStart()).Should().NotThrow();
    }

    private static async Task<ManagementHost> StartedAsync(string? environment = null)
    {
        var host = ManagementHost.Create(
            bootstrapSubject: Root,
            services: s =>
            {
                if (environment is not null)
                    s.AddSingleton<IHostEnvironment>(new TestEnvironment(environment));
            });
        await host.StartAsync();
        return host;
    }

    /// <summary>Two management permissions and a business permission, granted by the administrator.</summary>
    private static async Task GrantAsync(ManagementHost host, string subject)
    {
        var parts = subject.Split(':', 2);
        foreach (var permission in new[] { "iam.roles.manage", "iam.roles.read", "invoices.archive" })
        {
            // The bootstrapped administrator holds no business permission, so that one is stored directly.
            if (permission.StartsWith("iam.", StringComparison.Ordinal))
            {
                var result = await host.As(Root, new GrantPermission(new SubjectRef(parts[0], parts[1]), permission, ScopeDto.None));
                result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
            }
            else
            {
                await StoreGrantAsync(host, parts[0], parts[1], permission);
            }
        }
    }

    private static async Task StoreGrantAsync(ManagementHost host, string kind, string id, string permission)
    {
        await using var scope = host.Host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.grant", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (inner, token) =>
            {
                var db = inner.GetRequiredService<IamDbContext>();
                db.Add(new DirectGrantEntity
                {
                    GrantId = Guid.NewGuid(), SubjectKind = kind, SubjectId = id, PermissionId = permission, CreatedAt = DateTimeOffset.UtcNow
                });
                await db.SaveChangesAsync(token);
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.grant"));
                return Unit.Default;
            });
        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
    }

    private static async Task<Either<Exception, Unit>> Dispatch(ManagementHost host, ExecutionIdentity identity, Command command)
    {
        await using var scope = host.Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(identity))
            return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    private static async Task<Either<Exception, T>> Query<T>(ManagementHost host, ExecutionIdentity identity, Query<T> query)
    {
        await using var scope = host.Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(identity))
            return await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, default);
    }

    private static async Task<IReadOnlyList<Grant>> BusinessGrants(ManagementHost host, ExecutionIdentity identity)
    {
        await using var scope = host.Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(identity))
        {
            var access = await scope.ServiceProvider.GetRequiredService<IAuthorizer>().For<Archive>().GetAccessAsync(default);
            return (await access.Match(h => h, e => throw e).GetGrantsAsync(default)).Match(g => g, e => throw e);
        }
    }

    private sealed class CustomProvider : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], [], null));
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

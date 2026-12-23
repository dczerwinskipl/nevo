using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam.Identity.Tests;

/// <summary>Architecture §7e with the real permissions: <c>NEvo.Iam.Identity</c> added to an existing IAM database.</summary>
public sealed class ManagementUpgradeTests
{
    private static readonly string[] Permissions = ["iam.accounts.manage", "iam.accounts.read", "iam.clients.manage"];

    private static async Task<IdentityHost> StartAsync(string database, CapturedLogs logs, bool identityModule, string? approval = null)
    {
        List<(string, string)> settings = [("Iam:Bootstrap:AdministratorSubject", "user:root")];
        if (approval is not null)
            settings.Add(("Iam:SystemRoleUpgrade", approval));
        var host = await IdentityHost.StartAsync(
            services: services => services.AddSingleton<ILoggerProvider>(logs),
            database: database,
            identityModule: identityModule,
            seed: false,
            settings: [.. settings]);
        host.KeepDatabase = true;
        return host;
    }

    private static async Task<LanguageExt.Either<Exception, LanguageExt.Unit>> As(IdentityHost host, string subject, Command command)
    {
        await using var scope = host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(subject))))
            return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    private static async Task<bool> CanList<T>(IdentityHost host, string subject, Query<T> query)
    {
        await using var scope = host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(subject))))
        {
            var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, default);
            result.IfLeft(error => error.Should().BeOfType<PermissionDeniedException>());
            return result.IsRight;
        }
    }

    private static string[] AdministratorPermissions(IdentityHost host)
        => host.Read(db => db.Set<RolePermission>().AsNoTracking()
            .Where(p => p.RoleId == "iam-administrator").Select(p => p.PermissionId).ToArray());

    [Fact]
    public async Task TheAdministratorRoleGetsTheAccountAndClientPermissionsOnlyThroughTheApprovedUpgrade()
    {
        var database = Path.Combine(Path.GetTempPath(), $"nevo-identity-upgrade-{Guid.NewGuid():N}.db");
        try
        {
            // The schema, as the host's migration would leave it; this host is never started.
            await using (var schema = await IdentityHost.StartAsync(database: database, start: false))
            {
                schema.KeepDatabase = true;
                await using var db = await schema.Services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync();
                await db.Database.EnsureCreatedAsync();
            }

            await using (var old = await StartAsync(database, new CapturedLogs(), identityModule: false))
            {
                AdministratorPermissions(old).Should().NotContain(Permissions);
                foreach (var subject in new[] { "current", "revoked" })
                {
                    IdentityHost.Ok(await As(old, "user:root",
                        new AssignRole(new SubjectRef("user", subject), "iam-administrator", ScopeDto.None, null)));
                }

                var assignment = old.Read(db => db.Set<RoleAssignmentEntity>().Single(a => a.SubjectId == "revoked").AssignmentId);
                IdentityHost.Ok(await As(old, "user:root", new RevokeAssignment(assignment.ToString("D"))));
            }

            var logs = new CapturedLogs();
            string version;
            await using (var unapproved = await StartAsync(database, logs, identityModule: true))
            {
                version = unapproved.Services.GetRequiredService<IamDefinitions>().AdministratorTemplate().Hash;
                AdministratorPermissions(unapproved).Should().NotContain(Permissions);
                var warning = logs.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)
                    .Should().ContainSingle(m => m.Contains(version)).Subject;
                warning.Should().ContainAll(Permissions);

                IdentityHost.Error(await As(unapproved, "user:current", new DeactivateAccount("nobody")))
                    .Should().BeOfType<PermissionDeniedException>();
                IdentityHost.Error(await As(unapproved, "user:current", new DeleteClient("nothing")))
                    .Should().BeOfType<PermissionDeniedException>();
                (await CanList(unapproved, "user:current", new ListAccounts())).Should().BeFalse();
                (await CanList(unapproved, "user:current", new ListClients())).Should().BeFalse();
            }

            await using var upgraded = await StartAsync(database, new CapturedLogs(), identityModule: true, approval: version);
            AdministratorPermissions(upgraded).Should().Contain(Permissions);

            (await CanList(upgraded, "user:current", new ListAccounts())).Should().BeTrue();
            (await CanList(upgraded, "user:current", new ListClients())).Should().BeTrue();
            IdentityHost.Ok(await As(upgraded, "user:current",
                new RegisterClient("reports", "Reports", null, ["authorization_code"], ["https://client.test/r"], null, null)));
            (await CanList(upgraded, "user:revoked", new ListAccounts())).Should().BeFalse();
            (await CanList(upgraded, "user:revoked", new ListClients())).Should().BeFalse();
            IdentityHost.Error(await As(upgraded, "user:revoked", new DeleteClient("reports"))).Should().BeOfType<PermissionDeniedException>();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }
}

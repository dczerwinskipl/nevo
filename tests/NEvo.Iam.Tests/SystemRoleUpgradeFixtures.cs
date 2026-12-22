using System.Reflection;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;
using static NEvo.Iam.Tests.RoleConcurrencyScenario;

namespace NEvo.Iam.Tests;

/// <summary>A test IAM management permission, as a module adds one to <c>iam-administrator</c>.</summary>
public sealed class ManageUsers : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.test.users.manage", "Manage users");
}

/// <summary>A test IAM management permission of a later definition.</summary>
public sealed class ManageSessions : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.test.sessions.manage", "Manage sessions");
}

/// <summary>
/// IAM hosts whose <c>iam-administrator</c> definition has a level: 0 is the built-in one, 1 adds <see cref="ManageUsers"/>, 2 adds
/// <see cref="ManageSessions"/> too.
/// </summary>
internal static class UpgradeScenario
{
    public const string Role = "iam-administrator";
    public const string Setting = "Iam:SystemRoleUpgrade";
    public const string Alice = "user:alice";
    public const string Bob = "user:bob";

    public static ManagementHost Create(
        int level, string? approval = null, string? path = null, string? sqlServer = null, IInterceptor? interceptor = null)
    {
        var host = ManagementHost.Create(
            bootstrapSubject: Root,
            path: path,
            sqlServer: sqlServer,
            interceptor: interceptor,
            permissions: a =>
            {
                if (level >= 1)
                    a.AddPermission<ManageUsers>();
                if (level >= 2)
                    a.AddPermission<ManageSessions>();
            },
            settings: approval is null ? [] : [(Setting, approval)]);

        // The real additions come from NEvo.Iam.Identity; a test assembly is not trusted, so the definition is extended directly.
        var management = (List<PermissionDescriptor>)typeof(IamDefinitions)
            .GetField("_management", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(host.Host.Provider.GetRequiredService<IamDefinitions>())!;
        if (level >= 1)
            management.Add(ManageUsers.Descriptor);
        if (level >= 2)
            management.Add(ManageSessions.Descriptor);
        return host;
    }

    public static string Version(this ManagementHost host)
        => host.Host.Provider.GetRequiredService<IamDefinitions>().AdministratorTemplate().Hash;

    /// <summary>The version of a definition level, as the operator learns it from another environment.</summary>
    public static async Task<string> VersionOf(int level)
    {
        await using var host = Create(level);
        return host.Version();
    }

    /// <summary>
    /// The database of the old definition: <c>root</c> and <c>alice</c> hold the system role, <c>bob</c> held it and was revoked.
    /// </summary>
    public static async Task Install(ManagementHost old)
    {
        await old.StartAsync();
        ShouldSucceed(await old.As(Root, new AssignRole(User("alice"), Role, ScopeDto.None, null)));
        ShouldSucceed(await old.As(Root, new AssignRole(User("bob"), Role, ScopeDto.None, null)));
        ShouldSucceed(await old.As(Root, new RevokeAssignment(old.Assignments(Bob).Single().AssignmentId.ToString("D"))));
    }

    public static async Task<Exception?> TryStart(ManagementHost host)
    {
        try
        {
            await host.StartAsync();
            return null;
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    public static RoleEntity SystemRole(this ManagementHost host) => host.Rows<RoleEntity>().Single(r => r.RoleId == Role);

    public static RoleTemplateProposal Proposal(this ManagementHost host, string version)
        => host.Rows<RoleTemplateProposal>().Single(p => p.TemplateId == Role && p.TemplateHash == version);

    public static List<AuditRecord> Upgrades(this ManagementHost host)
        => host.Successes().Where(a => a.Action == IamSystemRoleUpgrade.UpgradedAction).ToList();

    public static List<AuditRecord> LostUpgrades(this ManagementHost host)
        => host.Failures().Where(a => a.Operation == IamSystemRoleUpgrade.Operation).ToList();

    public static List<string> Warnings(this ManagementHost host)
        => host.Logs.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains("pending upgrade", StringComparison.Ordinal))
            .Select(e => e.Message).ToList();

    public static int Repeats(this ManagementHost host)
        => host.Logs.Entries.Count(e => e.Message.Contains("lost attempt", StringComparison.Ordinal));
}

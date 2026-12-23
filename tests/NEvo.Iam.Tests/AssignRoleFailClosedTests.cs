using System.ComponentModel.DataAnnotations;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>
/// AssignRole fails closed on the stored permissions of the role (DEC-17, review of attempt 2): a permission this host does
/// not register, or one that is <c>Missing</c> in the catalog, is never skipped by anti-escalation. Hosts with different
/// permission sets share one SQLite file.
/// </summary>
public sealed class AssignRoleFailClosedTests : IAsyncLifetime
{
    private const string Root = "user:root";
    private const string Delegate = "user:delegate";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-iam-failclosed-{Guid.NewGuid():N}.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
        return Task.CompletedTask;
    }

    private static void ShouldSucceed<T>(Either<Exception, T> result)
        => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    /// <summary>
    /// Host 1 registers <c>invoices.export</c>; the root creates role <c>exporters</c> with it and gives the delegate only
    /// <c>iam.access.manage</c>. On host 1 the delegate cannot assign the role to themselves.
    /// </summary>
    private async Task<ManagementHost> StartExportingHost()
    {
        var host = ManagementHost.Create(
            bootstrapSubject: Root, grants: ["invoices.export"], path: _path, permissions: a => a.AddPermission<ExportInvoices>());
        await host.StartAsync();

        ShouldSucceed(await host.As(Root, new CreateRole("exporters", "Exporters", ["invoices.export"])));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("delegate"), "iam.access.manage", ScopeDto.None)));

        var refused = await host.As(Delegate, new AssignRole(User("delegate"), "exporters", ScopeDto.None, null));
        refused.IsLeft.Should().BeTrue();
        refused.IfLeft(e => e.Should().BeAssignableTo<UnauthorizedAccessException>(e.ToString()));
        return host;
    }

    private static void ShouldBeRefusedNaming(Either<Exception, Unit> result, string text)
    {
        result.IsLeft.Should().BeTrue("a stored permission of the role that does not resolve here fails closed");
        result.IfLeft(e =>
        {
            e.Should().BeOfType<ValidationException>(e.ToString());
            e.Message.Should().Contain("invoices.export").And.Contain(text);
        });
    }

    [Fact]
    public async Task AHostThatDoesNotRegisterARolePermission_RefusesToAssignTheRole_AndNothingIsGranted()
    {
        await using var exporting = await StartExportingHost();
        var failuresBefore = exporting.Failures().Count;

        // Another application source on the same database, without invoices.export (rolling deployment, another application).
        await using var other = ManagementHost.Create(
            path: _path, services: s => s.PostConfigure<IamOptions>(o => o.ApplicationSource = "billing"));
        await other.StartAsync();
        exporting.Rows<CatalogPermission>().Should().Contain(p => p.PermissionId == "invoices.export" && p.Status == CatalogStatus.Active,
            "the other source leaves the exporting source's catalog entries alone");

        var result = await other.As(Delegate, new AssignRole(User("delegate"), "exporters", ScopeDto.None, null));

        ShouldBeRefusedNaming(result, "not registered");
        exporting.Assignments(Delegate).Should().BeEmpty();
        (await exporting.GrantsOf<ExportInvoices>(Delegate)).Should().BeEmpty("host 1 resolves no effective invoices.export grant");
        exporting.Failures().Skip(failuresBefore).Should().ContainSingle().Which.Should().Match<AuditRecord>(r =>
            r.Operation == "iam.access.assign-role" && r.Outcome == AuditOutcome.Failed && r.ReasonCode == "validation" && r.ActorId == "delegate");
    }

    [Fact]
    public async Task ARolePermissionMissingFromTheCatalog_FailsClosed_EvenOnAHostThatRegistersIt()
    {
        await using var exporting = await StartExportingHost();

        // A host of the same source without invoices.export starts: the catalog marks it Missing.
        await using (var shrunk = ManagementHost.Create(path: _path))
            await shrunk.StartAsync();
        exporting.Rows<CatalogPermission>().Should().Contain(p => p.PermissionId == "invoices.export" && p.Status == CatalogStatus.Missing);
        var failuresBefore = exporting.Failures().Count;

        // Even the root, who holds invoices.export, cannot assign a role whose permission is no longer active.
        var result = await exporting.As(Root, new AssignRole(User("delegate"), "exporters", ScopeDto.None, null));

        ShouldBeRefusedNaming(result, "not an active catalog permission");
        exporting.Assignments(Delegate).Should().BeEmpty();
        (await exporting.GrantsOf<ExportInvoices>(Delegate)).Should().BeEmpty();
        exporting.Failures().Skip(failuresBefore).Should().ContainSingle().Which.ReasonCode.Should().Be("validation");
    }
}

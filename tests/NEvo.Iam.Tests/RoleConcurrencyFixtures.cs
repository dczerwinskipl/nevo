using System.Text.Json;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;
using NEvo.Transactions;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>The revision-advance save: the save in which a tracked <see cref="RoleEntity"/> has a modified <c>Revision</c>.</summary>
internal static class RevisionAdvance
{
    public static bool IsSaving(DbContext? context)
        => context is not null && context.ChangeTracker.Entries<RoleEntity>().Any(e => e.Metadata.FindProperty("Revision") is not null && e.Property("Revision").IsModified);
}

/// <summary>
/// Holds one operation at its revision-advance save (or the save <c>when</c> selects) until it is released, so another operation can commit in between. The
/// signals order the operations; the timeout only fails a hung test.
/// </summary>
internal sealed class HoldAtAdvance(Func<DbContext?, bool>? when = null) : SaveChangesInterceptor
{
    private readonly Func<DbContext?, bool> _when = when ?? RevisionAdvance.IsSaving;
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(60);
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _armed;

    /// <summary>
    /// Runs <paramref name="held"/> up to its revision-advance save, then <paramref name="other"/> to its end, then lets
    /// <paramref name="held"/> continue.
    /// </summary>
    public async Task<(THeld Held, TOther Other)> Interleave<THeld, TOther>(Func<Task<THeld>> held, Func<Task<TOther>> other)
    {
        Volatile.Write(ref _armed, 1);
        var holding = Task.Run(held);
        await Task.WhenAny(_held.Task, holding).WaitAsync(Hung);
        _held.Task.IsCompleted.Should().BeTrue("the held operation must reach its revision-advance save");

        TOther committed;
        try
        {
            committed = await Task.Run(other).WaitAsync(Hung);
        }
        finally
        {
            _released.TrySetResult();
        }

        return (await holding.WaitAsync(Hung), committed);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_when(eventData.Context) && Interlocked.Exchange(ref _armed, 0) == 1)
        {
            _held.TrySetResult();
            await _released.Task.WaitAsync(Hung, cancellationToken);
        }

        return result;
    }
}

internal static class RoleConcurrencyScenario
{
    public const string Root = "user:root";

    /// <summary>May give <c>invoices.read</c> on tenant B.</summary>
    public const string X = "user:x";

    /// <summary>Manages roles and may give <c>invoices.approve</c> on tenant A only.</summary>
    public const string Y = "user:y";

    public const string Z = "user:z";

    public static void ShouldSucceed<T>(Either<Exception, T> result)
        => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    public static void ShouldBeDenied(Either<Exception, Unit> result)
    {
        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeAssignableTo<UnauthorizedAccessException>(e.ToString()));
    }

    public static void ShouldConflict<T>(Either<Exception, T> result, string roleId)
    {
        result.IsLeft.Should().BeTrue("the role changed after the operation read it");
        result.IfLeft(e =>
        {
            e.GetType().Name.Should().Be("IamConcurrencyConflictException", e.ToString());
            e.GetType().GetProperty("RoleId")!.GetValue(e).Should().Be(roleId);
        });
    }

    /// <summary>The root (bootstrap), the actors X and Y, the role <c>clerk</c> with <c>invoices.read</c> and no assignee.</summary>
    public static async Task SetUp(ManagementHost host)
    {
        await host.StartAsync();
        ShouldSucceed(await host.As(Root, new CreateRole("clerk", "Clerk", ["invoices.read"])));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "iam.access.manage", ScopeDto.None)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.read", Tenants("B"))));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("y"), "iam.roles.manage", ScopeDto.None)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("y"), "iam.access.manage", ScopeDto.None)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("y"), "invoices.approve", Tenants("A"))));
    }

    public static string[] PermissionsOf(this ManagementHost host, string roleId)
        => host.Rows<RolePermission>().Where(p => p.RoleId == roleId).Select(p => p.PermissionId).Order(StringComparer.Ordinal).ToArray();

    public static List<AuditRecord> Conflicts(this ManagementHost host)
        => host.Audits().Where(a => a.ReasonCode == "concurrency-conflict").ToList();

    /// <summary>A pending proposal for a role created from a template, written through an audited operation.</summary>
    public static async Task<Guid> SeedProposal(this ManagementHost host, string templateId, params string[] permissions)
    {
        var id = Guid.NewGuid();
        await using var scope = host.Host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.seed", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
            {
                inner.GetRequiredService<IamDbContext>().Add(new RoleTemplateProposal
                {
                    Id = id,
                    TemplateId = templateId,
                    RoleId = templateId,
                    TemplateHash = id.ToString("N"),
                    DisplayName = templateId,
                    Permissions = JsonSerializer.Serialize(permissions),
                    Status = ProposalStatus.Pending,
                    CreatedAt = DateTimeOffset.UtcNow
                });
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.seed"));
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            });
        ShouldSucceed(result);
        return id;
    }
}

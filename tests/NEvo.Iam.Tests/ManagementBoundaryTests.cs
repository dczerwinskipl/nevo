using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Iam.Management;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>§7b tests owned by the management Task (T11, T16, T22, T23), on a SQLite file database with fresh-scope checks.</summary>
public sealed class ManagementBoundaryTests
{
    private const string Root = "user:root";

    private static async Task<ManagementHost> Start(bool inbox = false, Action<IServiceCollection>? services = null)
    {
        var host = ManagementHost.Create(bootstrapSubject: Root, grants: ["invoices.read"], inbox: inbox, services: services);
        await host.StartAsync();
        host.Host.Timeline.Clear();
        return host;
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
                    yield return inner;
        }
    }

    [Fact]
    public async Task T11_AnIamCommandInsideABusinessStoreTransactionFailsOnTheStoreMismatch_WithNoIamRow()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nevo-biz-{Guid.NewGuid():N}.db");
        try
        {
            await using var host = await Start(services: s =>
            {
                s.AddDbContext<BusinessDb>(o => o.UseSqlite($"Data Source={path};Pooling=False")
                    .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)));
                s.AddEntityFrameworkTransactions(b => b.AddDbContext<BusinessDb>("business"));
            });
            using (var business = host.Host.Provider.CreateScope())
                business.ServiceProvider.GetRequiredService<BusinessDb>().Database.EnsureCreated();

            Either<Exception, Unit> inner = Unit.Default;
            await using var scope = host.Host.Scope();
            Either<Exception, int> outer;
            using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(Root))))
            {
                outer = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, int>(
                    new TransactionPolicy(StoreKey: "business"), async (sp, token) =>
                    {
                        sp.GetRequiredService<BusinessDb>().Rows.Add(new BusinessRow());
                        await sp.GetRequiredService<BusinessDb>().SaveChangesAsync(token);
                        inner = await sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new CreateRole("mixed", "Mixed", []), token);
                        return inner.Match<Either<Exception, int>>(_ => 1, e => e);
                    });
            }

            inner.IsLeft.Should().BeTrue();
            inner.IfLeft(e => Chain(e).Should().Contain(x => x is TransactionGuaranteeException, e.ToString()));
            outer.IsLeft.Should().BeTrue();
            host.Rows<RoleEntity>().Should().NotContain(r => r.RoleId == "mixed");
            host.Successes().Should().NotContain(r => r.Operation == "iam.roles.create");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task T16_NestedAndJoinedIamCommandsWithAFailingInner_OneFailureRecordPerFailedOperation()
    {
        await using var host = await Start();
        var outerId = Guid.Empty;

        var result = await host.As(Root, new Work(async s =>
        {
            outerId = s.OperationId;
            var created = await s.Dispatch(new CreateRole("joined", "Joined", ["invoices.read"]));
            if (created.IsLeft)
                return created;
            return await s.Dispatch(new AssignRole(User("x"), "no-such-role", ScopeDto.None, null));
        }));

        result.IsLeft.Should().BeTrue();
        host.Rows<RoleEntity>().Should().NotContain(r => r.RoleId == "joined");
        var failures = host.Failures();
        failures.Should().HaveCount(3);
        failures.Select(f => f.OperationId).Distinct().Should().HaveCount(3, "exactly one record per failed operation");
        failures.Single(f => f.Operation == "test.work").Should().Match<AuditRecord>(f => f.OperationId == outerId && f.Outcome == AuditOutcome.Failed && f.ReasonCode == "validation");
        failures.Single(f => f.Operation == "iam.roles.create").Should().Match<AuditRecord>(f => f.ReasonCode == "rolled-back-with-enclosing" && f.ParentOperationId == outerId);
        failures.Single(f => f.Operation == "iam.access.assign-role").Should().Match<AuditRecord>(f => f.ReasonCode == "validation" && f.ParentOperationId == outerId);
        host.Successes().Should().NotContain(r => r.Operation == "iam.roles.create" || r.Operation == "test.work");
    }

    [Fact]
    public async Task T16_NestedAndJoinedIamCommandsThatSucceed_EachCarryTheirOwnOperationId()
    {
        await using var host = await Start();

        var result = await host.As(Root, new Work(async s =>
        {
            var created = await s.Dispatch(new CreateRole("joined", "Joined", ["invoices.read"]));
            if (created.IsLeft)
                return created;
            var assigned = await s.Dispatch(new AssignRole(User("x"), "joined", ManagementHost.Tenants("A"), null));
            s.Record();
            return assigned;
        }));

        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        var records = host.Successes().Where(r => r.Operation is "test.work" or "iam.roles.create" or "iam.access.assign-role").ToList();
        records.Should().HaveCount(3);
        records.Select(r => r.OperationId).Distinct().Should().HaveCount(3);
        host.Failures().Should().BeEmpty();
    }

    [Fact]
    public async Task T22_AStage200DenialWithAMessageTransaction_WritesExactlyOneDeniedRecordAfterTheRollback()
    {
        await using var host = await Start();

        var result = await host.As("user:eve", new CreateRole("sneaky", "Sneaky", []));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeAssignableTo<UnauthorizedAccessException>());
        var denial = host.Failures().Should().ContainSingle().Subject;
        denial.Should().Match<AuditRecord>(r => r.Outcome == AuditOutcome.Denied && r.ReasonCode == "permission-denied"
            && r.Operation == "iam.roles.create" && r.ActorKind == "user" && r.ActorId == "eve" && r.CorrelationId != null);
        host.Failures().Should().NotContain(r => r.ReasonCode == "audit-missing");

        var events = host.Host.Timeline.Events;
        events.Should().Contain("ROLLBACK", "the message transaction on nevo-iam rolled back");
        events.ToList().IndexOf("ROLLBACK").Should().BeLessThan(events.ToList().LastIndexOf("INSERT audit_records"), "the failure record is written after the rollback");
        host.Rows<RoleEntity>().Should().NotContain(r => r.RoleId == "sneaky");
    }

    [Fact]
    public async Task T23_AHandlerInboxDuplicate_IsRightWithoutInvocation_AndWritesNoRecord()
    {
        await using var host = await Start(inbox: true);
        var command = new CreateRole("once", "Once", ["invoices.read"]);

        (await host.As(Root, command)).IsRight.Should().BeTrue();
        var duplicate = await host.As(Root, command);

        duplicate.IsRight.Should().BeTrue(duplicate.Match(_ => "", e => e.ToString()));
        host.Rows<RoleEntity>().Count(r => r.RoleId == "once").Should().Be(1);
        host.Successes().Count(r => r.Action == "iam.role.created").Should().Be(1);
        host.Failures().Should().BeEmpty("no completeness failure and no record for the duplicate");
    }
}

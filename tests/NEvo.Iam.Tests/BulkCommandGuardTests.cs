using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

/// <summary>T21: bulk DML is checked per execution, also for executions served from EF's query cache.</summary>
public sealed class BulkCommandGuardTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();

    public async Task InitializeAsync()
    {
        _host.WithMessaging().WithIam().Build();
        await _host.Seed(new TestRole { Id = "t1", Name = "target" }, new TestRole { Id = "t2", Name = "target" }, new TestRole { Id = "k", Name = "keep" });
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static TransactionPolicy Policy => new(StoreKey: IamPersistence.StoreKey);

    private static Task<int> Execute(IamDbContext db, string command, CancellationToken token = default)
        => command == "delete"
            ? db.Set<TestRole>().Where(r => r.Name == "target").ExecuteDeleteAsync(token)
            : db.Set<TestRole>().Where(r => r.Name == "target").ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "changed"), token);

    [Theory]
    [InlineData("delete")]
    [InlineData("update")]
    public async Task T21_WarmCachedBulkCommandIsRejectedBeforeSqlOutsideAnOperationAndInsideABareTransaction(string command)
    {
        var verb = command == "delete" ? "DELETE Roles" : "UPDATE Roles";
        int compilationsAfterFirst = 0, compilationsAfterSecond = 0;

        await using (var scope = _host.Scope())
        {
            var inside = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>("test.bulk", Policy, async (inner, token) =>
            {
                var db = inner.GetRequiredService<IamDbContext>();
                (await Execute(db, command, token)).Should().Be(2, "allowed inside the operation");
                compilationsAfterFirst = _host.Compilations.Count;
                await Execute(db, command, token);
                compilationsAfterSecond = _host.Compilations.Count;
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.bulk"));
                return new InvalidOperationException("roll back to keep the rows");
            });
            inside.IsLeft.Should().BeTrue();
        }

        compilationsAfterSecond.Should().Be(compilationsAfterFirst, "the second identical execution is served from the query cache");
        _host.Timeline.Events.Count(e => e.StartsWith(verb)).Should().Be(2);

        await using (var scope = _host.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            var bare = await scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>().ExecuteInTransactionAsync(
                new EfTransactionOptions(StoreKey: IamPersistence.StoreKey),
                async (_, token) =>
                {
                    await Execute(db, command, token);
                    return Unit.Default;
                });
            bare.IsLeft.Should().BeTrue("a coordinator transaction without an audited operation is not enough");
            bare.IfLeft(e => e.Should().BeOfType<AuditOperationRequiredException>());
        }

        await using (var scope = _host.Scope())
        {
            var outside = () => Execute(scope.ServiceProvider.GetRequiredService<IamDbContext>(), command);
            await outside.Should().ThrowAsync<AuditOperationRequiredException>();
        }

        _host.Compilations.Count.Should().Be(compilationsAfterFirst, "the rejected executions were cache hits as well");
        _host.Timeline.Events.Count(e => e.StartsWith(verb)).Should().Be(2, "no rejected command reached the database");
        _host.Roles().Select(r => (r.Id, r.Name)).Should().Equal(("k", "keep"), ("t1", "target"), ("t2", "target"));
    }

    [Fact]
    public async Task BulkCommandInsideAnOperationIsAttributedAndNeedsItsOwnAudit()
    {
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>("test.bulk", Policy, async (inner, token) =>
        {
            await Execute(inner.GetRequiredService<IamDbContext>(), "delete", token);
            return Unit.Default;
        });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditRecordMissingException>());
        _host.Roles().Should().HaveCount(3);
    }
}

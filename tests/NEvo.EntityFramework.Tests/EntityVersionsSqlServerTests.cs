using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Tests;
using NEvo.Transactions;

namespace NEvo.EntityFramework.Tests;

[Trait("Category", "SqlServer")]
public sealed class EntityVersionsSqlServerTests
{
    private static ServiceProvider BuildProvider(string connectionString, bool retryOnConcurrencyConflict)
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkSharedConnection(_ => new SqlConnection(connectionString));
        services.AddTransactionalDbContext<EntityVersionsTests.VersionedDb>((_, connection, options) => options.UseSqlServer(connection));
        services.AddTransactionalExecution(o =>
        {
            o.Retry.RetryOnConcurrencyConflict = retryOnConcurrencyConflict;
            o.Retry.MaxRetryAttempts = 3;
            o.Retry.BaseDelay = TimeSpan.Zero;
            o.Retry.MaxDelay = TimeSpan.Zero;
            o.Retry.UseJitter = false;
        });
        return services.BuildServiceProvider();
    }

    private static async Task<Guid> SeedAsync(IServiceProvider provider, int id, string name, int count = 0)
    {
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var created = await executor.ExecuteAsync<EntityVersionsTests.VersionedDb, Guid>(TransactionPolicy.Required, async (db, ct) =>
        {
            var item = new EntityVersionsTests.VersionedItem { Id = id, Name = name, Count = count };
            db.Items.Add(item);
            await db.SaveChangesAsync(ct);
            return db.VersionOf(item);
        });
        return created.Should().BeRight().Subject;
    }

    [SqlServerFact]
    public async Task ConcurrentUpdate_WhenSecondWriterLosesRaceAfterRequireVersionOnSqlServer_RetriesOnceAndReturnsOutdatedVersion()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using (var setup = new EntityVersionsTests.VersionedDb(
            new DbContextOptionsBuilder<EntityVersionsTests.VersionedDb>().UseSqlServer(database.ConnectionString).Options))
        {
            await setup.Database.EnsureCreatedAsync();
        }

        await using var provider = BuildProvider(database.ConnectionString, retryOnConcurrencyConflict: true);
        var initialVersion = await SeedAsync(provider, 1, "initial");

        var secondPassedCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCommitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAttempts = 0;

        // Act
        var secondTask = Task.Run(async () =>
        {
            await using var scope = provider.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            return await executor.ExecuteAsync<EntityVersionsTests.VersionedDb, Guid>(
                TransactionPolicy.Required with { RetryMode = TransactionRetryMode.Enabled },
                async (db, ct) =>
                {
                    secondAttempts++;
                    var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                    return await db.RequireVersion(item, initialVersion).BindAsync(async current =>
                    {
                        if (secondAttempts == 1)
                        {
                            secondPassedCheck.TrySetResult();
                            await firstCommitted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                        }

                        current.Name = "second";
                        await db.SaveChangesAsync(ct);
                        return Either<Exception, Guid>.Right(db.VersionOf(current));
                    });
                });
        });

        await secondPassedCheck.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Guid firstVersion;
        await using (var firstScope = provider.CreateAsyncScope())
        {
            var executor = firstScope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var firstResult = await executor.ExecuteAsync<EntityVersionsTests.VersionedDb, Guid>(
                TransactionPolicy.Required,
                async (db, ct) =>
                {
                    var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                    return await db.RequireVersion(item, initialVersion).BindAsync(async current =>
                    {
                        current.Name = "first";
                        await db.SaveChangesAsync(ct);
                        return Either<Exception, Guid>.Right(db.VersionOf(current));
                    });
                });
            firstVersion = firstResult.Should().BeRight().Subject;
        }

        firstCommitted.TrySetResult();
        var secondResult = await secondTask;

        // Assert
        secondResult.Should().BeLeft().Which.Should().BeOfType<OutdatedVersionException>();
        secondAttempts.Should().Be(2);

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<EntityVersionsTests.VersionedDb>();
        var stored = await verifyDb.Items.SingleAsync(x => x.Id == 1);
        stored.Name.Should().Be("first");
        verifyDb.VersionOf(stored).Should().Be(firstVersion);
    }

    [SqlServerFact]
    public async Task ConcurrentUpdate_WhenOrdinaryRaceOccursWithoutRequireVersionOnSqlServer_RetriesAndAppliesBothUpdates()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using (var setup = new EntityVersionsTests.VersionedDb(
            new DbContextOptionsBuilder<EntityVersionsTests.VersionedDb>().UseSqlServer(database.ConnectionString).Options))
        {
            await setup.Database.EnsureCreatedAsync();
        }

        await using var provider = BuildProvider(database.ConnectionString, retryOnConcurrencyConflict: true);
        var initialVersion = await SeedAsync(provider, 1, "counter", count: 0);

        var secondRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCommitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAttempts = 0;

        // Act
        var secondTask = Task.Run(async () =>
        {
            await using var scope = provider.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            return await executor.ExecuteAsync<EntityVersionsTests.VersionedDb, Guid>(
                TransactionPolicy.Required with { RetryMode = TransactionRetryMode.Enabled },
                async (db, ct) =>
                {
                    secondAttempts++;
                    var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                    if (secondAttempts == 1)
                    {
                        secondRead.TrySetResult();
                        await firstCommitted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                    }

                    item.Count += 1;
                    await db.SaveChangesAsync(ct);
                    return db.VersionOf(item);
                });
        });

        await secondRead.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Guid firstVersion;
        await using (var firstScope = provider.CreateAsyncScope())
        {
            var executor = firstScope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var firstResult = await executor.ExecuteAsync<EntityVersionsTests.VersionedDb, Guid>(
                TransactionPolicy.Required,
                async (db, ct) =>
                {
                    var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                    item.Count += 1;
                    await db.SaveChangesAsync(ct);
                    return db.VersionOf(item);
                });
            firstVersion = firstResult.Should().BeRight().Subject;
        }

        firstCommitted.TrySetResult();
        var secondResult = await secondTask;

        // Assert
        var finalVersion = secondResult.Should().BeRight().Subject;
        secondAttempts.Should().Be(2);
        finalVersion.Should().NotBe(initialVersion);
        finalVersion.Should().NotBe(firstVersion);

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<EntityVersionsTests.VersionedDb>();
        var stored = await verifyDb.Items.SingleAsync(x => x.Id == 1);
        stored.Count.Should().Be(2);
        verifyDb.VersionOf(stored).Should().Be(finalVersion);
    }
}

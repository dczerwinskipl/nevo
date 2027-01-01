using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Transactions;

namespace NEvo.EntityFramework.Tests;

public sealed class EntityVersionsTests : IDisposable
{
    private readonly SqliteConnection _keeper;
    private readonly string _connectionString;

    public EntityVersionsTests()
    {
        _connectionString = $"Data Source=file:versions_{Guid.NewGuid():N}?mode=memory&cache=shared";
        _keeper = new SqliteConnection(_connectionString);
        _keeper.Open();

        using var db = new VersionedDb(new DbContextOptionsBuilder<VersionedDb>().UseSqlite(_connectionString).Options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _keeper.Dispose();

    private ServiceProvider BuildProvider(bool retryOnConcurrencyConflict = false)
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection(_connectionString));
        services.AddTransactionalDbContext<VersionedDb>((_, connection, options) => options.UseSqlite(connection));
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

    [Fact]
    public async Task Insert_WhenEntityHasVersion_AssignsNonEmptyVersionReadableByVersionOfAndProjection()
    {
        // Arrange
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();

        // Act
        var created = await executor.ExecuteAsync<VersionedDb, Guid>(TransactionPolicy.Required, async (db, ct) =>
        {
            var item = new VersionedItem { Id = 1, Name = "alpha" };
            db.Items.Add(item);
            await db.SaveChangesAsync(ct);
            return db.VersionOf(item);
        });

        // Assert
        var version = created.Should().BeRight().Subject;
        version.Should().NotBe(Guid.Empty);

        await using var readScope = provider.CreateAsyncScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<VersionedDb>();
        var projected = await readDb.Items
            .AsNoTracking()
            .Where(x => x.Id == 1)
            .Select(x => EF.Property<Guid>(x, "Version"))
            .SingleAsync();
        projected.Should().Be(version);
    }

    [Fact]
    public async Task Update_WhenTrackedEntityChanges_AssignsNewVersion()
    {
        // Arrange
        await using var provider = BuildProvider();
        var initialVersion = await SeedItemAsync(provider, 1, "alpha");

        // Act
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var updated = await executor.ExecuteAsync<VersionedDb, Guid>(TransactionPolicy.Required, async (db, ct) =>
        {
            var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
            return await db.RequireVersion(item, initialVersion).BindAsync(async current =>
            {
                current.Name = "beta";
                await db.SaveChangesAsync(ct);
                return Either<Exception, Guid>.Right(db.VersionOf(current));
            });
        });

        // Assert
        var nextVersion = updated.Should().BeRight().Subject;
        nextVersion.Should().NotBe(Guid.Empty);
        nextVersion.Should().NotBe(initialVersion);
    }

    [Fact]
    public async Task Save_WhenTrackedEntityIsUnchanged_KeepsExistingVersion()
    {
        // Arrange
        await using var provider = BuildProvider();
        var initialVersion = await SeedItemAsync(provider, 1, "alpha");

        // Act
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var result = await executor.ExecuteAsync<VersionedDb, Guid>(TransactionPolicy.Required, async (db, ct) =>
        {
            var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
            return await db.RequireVersion(item, initialVersion).BindAsync(async current =>
            {
                current.Name = "alpha";
                await db.SaveChangesAsync(ct);
                return Either<Exception, Guid>.Right(db.VersionOf(current));
            });
        });

        // Assert
        result.Should().BeRight().Which.Should().Be(initialVersion);
    }

    [Fact]
    public async Task Insert_WhenDeletedEntityIsRecreatedWithSameId_AssignsDifferentVersionAndRejectsOldVersion()
    {
        // Arrange
        await using var provider = BuildProvider();
        var deletedVersion = await SeedItemAsync(provider, 1, "first");

        await using (var deleteScope = provider.CreateAsyncScope())
        {
            var executor = deleteScope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var deleted = await executor.ExecuteAsync<VersionedDb, Unit>(TransactionPolicy.Required, async (db, ct) =>
            {
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                db.Items.Remove(item);
                await db.SaveChangesAsync(ct);
                return Unit.Default;
            });
            deleted.IsRight.Should().BeTrue();
        }

        // Act
        var recreatedVersion = await SeedItemAsync(provider, 1, "second");

        await using var checkScope = provider.CreateAsyncScope();
        var checkDb = checkScope.ServiceProvider.GetRequiredService<VersionedDb>();
        var recreated = await checkDb.Items.SingleAsync(x => x.Id == 1);
        var checkOld = checkDb.RequireVersion(recreated, deletedVersion);

        // Assert
        recreatedVersion.Should().NotBe(deletedVersion);
        checkOld.Should().BeLeft().Which.Should().BeOfType<OutdatedVersionException>();
    }

    [Fact]
    public async Task Save_WhenEntityDoesNotOptInWithHasVersion_LeavesEntityAndClrVersionUntouched()
    {
        // Arrange
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();

        // Act
        var result = await executor.ExecuteAsync<VersionedDb, int>(TransactionPolicy.Required, async (db, ct) =>
        {
            var counter = new CounterItem { Id = 1, Name = "initial", Version = 7 };
            db.Counters.Add(counter);
            await db.SaveChangesAsync(ct);

            counter.Name = "changed";
            await db.SaveChangesAsync(ct);
            return counter.Version;
        });

        // Assert
        result.Should().BeRight().Which.Should().Be(7);

        await using var inspectScope = provider.CreateAsyncScope();
        var inspectDb = inspectScope.ServiceProvider.GetRequiredService<VersionedDb>();
        var loaded = await inspectDb.Counters.SingleAsync(x => x.Id == 1);
        var versionOfUnopted = () => inspectDb.VersionOf(loaded);
        var requireVersionUnopted = () => inspectDb.RequireVersion(loaded, Guid.Empty);
        versionOfUnopted.Should().Throw<InvalidOperationException>();
        requireVersionUnopted.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task VersionOfAndRequireVersion_WhenEntityIsDetached_ThrowInvalidOperationException()
    {
        // Arrange
        await using var provider = BuildProvider();
        await SeedItemAsync(provider, 1, "alpha");
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VersionedDb>();
        var detached = await db.Items.AsNoTracking().SingleAsync(x => x.Id == 1);

        // Act
        var versionOf = () => db.VersionOf(detached);
        var requireVersion = () => db.RequireVersion(detached, Guid.NewGuid());

        // Assert
        versionOf.Should().Throw<InvalidOperationException>();
        requireVersion.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task RequireVersion_WhenStaleNoOpRunsWithConflictRetryEnabled_ReturnsOutdatedVersionWithoutRetrying()
    {
        // Arrange
        await using var provider = BuildProvider(retryOnConcurrencyConflict: true);
        var staleVersion = await SeedItemAsync(provider, 1, "alpha");

        // Another user updates Name to "beta", advancing the version.
        await using (var otherScope = provider.CreateAsyncScope())
        {
            var otherExecutor = otherScope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var updated = await otherExecutor.ExecuteAsync<VersionedDb, Unit>(TransactionPolicy.Required, async (db, ct) =>
            {
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                item.Name = "beta";
                await db.SaveChangesAsync(ct);
                return Unit.Default;
            });
            updated.IsRight.Should().BeTrue();
        }

        // Act: caller tries to set Name to "beta" (a no-op on current state) using staleVersion.
        var attempts = 0;
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var result = await executor.ExecuteAsync<VersionedDb, Guid>(
            TransactionPolicy.Required with { RetryMode = TransactionRetryMode.Enabled },
            async (db, ct) =>
            {
                attempts++;
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                return await db.RequireVersion(item, staleVersion).BindAsync(async current =>
                {
                    current.Name = "beta";
                    await db.SaveChangesAsync(ct);
                    return Either<Exception, Guid>.Right(db.VersionOf(current));
                });
            });

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<OutdatedVersionException>();
        attempts.Should().Be(1);
    }

    [Fact]
    public async Task Update_WhenRowChangesAfterRequireVersion_MapsDatabaseRaceToConcurrencyConflict()
    {
        // Arrange
        await using var provider = BuildProvider(retryOnConcurrencyConflict: false);
        var seenVersion = await SeedItemAsync(provider, 1, "alpha");
        var concurrentVersion = Guid.NewGuid();

        // Act
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var result = await executor.ExecuteAsync<VersionedDb, Guid>(
            TransactionPolicy.Required,
            async (db, ct) =>
            {
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                return await db.RequireVersion(item, seenVersion).BindAsync(async current =>
                {
                    // Row version changes in the database after RequireVersion succeeded.
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE Items SET Version = {concurrentVersion} WHERE Id = {1}", ct);

                    current.Name = "mine";
                    await db.SaveChangesAsync(ct);
                    return Either<Exception, Guid>.Right(db.VersionOf(current));
                });
            });

        // Assert
        var error = result.Should().BeLeft().Subject;
        error.GetType().Should().Be(typeof(ConcurrencyConflictException));
        error.InnerException.Should().BeOfType<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task Delete_WhenRowChangesAfterRequireVersion_MapsDatabaseRaceToConcurrencyConflict()
    {
        // Arrange
        await using var provider = BuildProvider(retryOnConcurrencyConflict: false);
        var seenVersion = await SeedItemAsync(provider, 1, "alpha");
        var concurrentVersion = Guid.NewGuid();

        // Act
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var result = await executor.ExecuteAsync<VersionedDb, Unit>(
            TransactionPolicy.Required,
            async (db, ct) =>
            {
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                return await db.RequireVersion(item, seenVersion).BindAsync(async current =>
                {
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE Items SET Version = {concurrentVersion} WHERE Id = {1}", ct);

                    db.Items.Remove(current);
                    await db.SaveChangesAsync(ct);
                    return Either<Exception, Unit>.Right(Unit.Default);
                });
            });

        // Assert
        var error = result.Should().BeLeft().Subject;
        error.GetType().Should().Be(typeof(ConcurrencyConflictException));
        error.InnerException.Should().BeOfType<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task Update_WhenOrdinaryLostRaceOccursWithoutRequireVersion_RetriesAndSucceeds()
    {
        // Arrange
        await using var provider = BuildProvider(retryOnConcurrencyConflict: true);
        await SeedItemAsync(provider, 1, "alpha");
        var attempts = 0;

        // Act
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var result = await executor.ExecuteAsync<VersionedDb, Guid>(
            TransactionPolicy.Required with { RetryMode = TransactionRetryMode.Enabled },
            async (db, ct) =>
            {
                attempts++;
                var item = await db.Items.SingleAsync(x => x.Id == 1, ct);
                if (attempts == 1)
                {
                    // Simulate another writer changing the row before SaveChangesAsync.
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE Items SET Version = {Guid.NewGuid()} WHERE Id = {1}", ct);
                }

                item.Name = "beta";
                await db.SaveChangesAsync(ct);
                return db.VersionOf(item);
            });

        // Assert
        result.Should().BeRight().Which.Should().NotBe(Guid.Empty);
        attempts.Should().Be(2);
    }

    private static async Task<Guid> SeedItemAsync(IServiceProvider provider, int id, string name)
    {
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var created = await executor.ExecuteAsync<VersionedDb, Guid>(TransactionPolicy.Required, async (db, ct) =>
        {
            var item = new VersionedItem { Id = id, Name = name };
            db.Items.Add(item);
            await db.SaveChangesAsync(ct);
            return db.VersionOf(item);
        });
        return created.Should().BeRight().Subject;
    }

    public sealed class VersionedItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    public sealed class CounterItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Version { get; set; }
    }

    public sealed class VersionedDb(DbContextOptions<VersionedDb> options) : DbContext(options)
    {
        public DbSet<VersionedItem> Items => Set<VersionedItem>();
        public DbSet<CounterItem> Counters => Set<CounterItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<VersionedItem>(entity =>
            {
                entity.HasKey(x => x.Id);
                entity.Property(x => x.Id).ValueGeneratedNever();
                entity.HasVersion();
            });

            modelBuilder.Entity<CounterItem>(entity =>
            {
                entity.HasKey(x => x.Id);
                entity.Property(x => x.Id).ValueGeneratedNever();
            });
        }
    }
}

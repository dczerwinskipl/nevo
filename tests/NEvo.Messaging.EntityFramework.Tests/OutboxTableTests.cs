using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Tests;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>The outbox table of the package's own mapping, and the upgrade of the table of the former one.</summary>
public sealed class OutboxTableTests
{
    [Fact]
    public void Order_RisesWithEveryNewMessage()
    {
        var orders = Enumerable.Range(0, 10_000).Select(_ => Message("p").Order).ToList();

        orders.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task EventsPublishedInOneTransaction_AreReadBackInThatOrder_OnSqlite()
    {
        using var database = new SqliteInMemoryDatabase();

        await PublishSixAndReadBackAsync(o => o.UseSqlite(database.Connection));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task EventsPublishedInOneTransaction_AreReadBackInThatOrder_OnSqlServer()
    {
        await using var database = await SqlServerDatabase.CreateAsync();

        await PublishSixAndReadBackAsync(o => o.UseSqlServer(database.ConnectionString));
    }

    [Fact]
    public async Task RowsWithAReceiver_AreNotGivenToTheApplicationsPublisher()
    {
        using var database = new SqliteInMemoryDatabase();
        await using var context = new CurrentContext(Options<CurrentContext>(o => o.UseSqlite(database.Connection)));
        await context.Database.EnsureCreatedAsync();
        var own = Message("own");
        var delivered = Message("delivered");
        delivered.Receiver = "availability";
        context.OutboxMessages.AddRange(delivered, own);
        await context.SaveChangesAsync();

        var result = await new EntityFrameworkMessageOutbox(context).GetMessagesToPublishAsync(10);

        result.ExpectRight().Select(m => m.MessageId).Should().Equal(own.MessageId);
    }

    [Fact]
    public async Task Upgrade_KeepsRowsAndOrder_AndTheTableEqualsTheModel_OnSqlite()
    {
        using var upgraded = new SqliteInMemoryDatabase();
        using var fresh = new SqliteInMemoryDatabase();

        await UpgradeAsync(o => o.UseSqlite(upgraded.Connection), o => o.UseSqlite(fresh.Connection), "nEvo", clustered: false,
            identityOrder: false, DescribeSqlite);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("nEvo", false)]
    [InlineData("nEvo", true)]
    [InlineData("messaging", true)]
    public async Task Upgrade_KeepsRowsAndOrder_AndTheTableEqualsTheModel_OnSqlServer(string schema, bool clustered)
    {
        await using var upgraded = await SqlServerDatabase.CreateAsync();
        await using var fresh = await SqlServerDatabase.CreateAsync();

        await UpgradeAsync(o => o.UseSqlServer(upgraded.ConnectionString), o => o.UseSqlServer(fresh.ConnectionString), schema, clustered,
            identityOrder: true, DescribeSqlServer);
    }

    /// <summary><c>dotnet ef migrations script</c> writes the statements into one text, where each has to end by itself.</summary>
    [Fact]
    public async Task Upgrade_AsAGeneratedScript_KeepsTheRows_OnSqlite()
    {
        using var database = new SqliteInMemoryDatabase();
        var ids = await CreateFormerTableAsync(o => o.UseSqlite(database.Connection), "nEvo", clustered: false, identityOrder: false);
        await using var context = new ScriptedContext(Options<ScriptedContext>(o => o.UseSqlite(database.Connection)));
        var script = context.GetService<IMigrator>().GenerateScript();

        await using var command = database.Connection.CreateCommand();
        command.CommandText = script;
        await command.ExecuteNonQueryAsync();

        await using var upgraded = new CurrentContext(Options<CurrentContext>(o => o.UseSqlite(database.Connection)));
        var rows = await upgraded.OutboxMessages.AsNoTracking().OrderBy(m => m.Order).ToListAsync();
        rows.Select(r => r.MessageId).Should().Equal(ids);
        rows.Should().OnlyContain(r => r.Receiver == "");
    }

    [Fact]
    public void Upgrade_IsRefusedForAnotherProvider()
    {
        var upgrade = () => new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL").UpgradeNevoOutbox();

        upgrade.Should().Throw<NotSupportedException>();
    }

    private static async Task PublishSixAndReadBackAsync(Action<DbContextOptionsBuilder> provider)
    {
        var services = new ServiceCollection();
        services.AddDbContext<CurrentContext>(provider);
        services.AddEntityFrameworkMessageTransactions<CurrentContext>();
        services.AddEntityFrameworkOutbox<CurrentContext>();
        await using var root = services.BuildServiceProvider();
        await using (var scope = root.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CurrentContext>().Database.EnsureCreatedAsync();

        string[] published = ["1", "2", "3", "4", "5", "6"];
        await using (var scope = root.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IMessageOutbox>();
            var result = await scope.ServiceProvider.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
            {
                foreach (var payload in published)
                    (await outbox.SaveMessageAsync(new MessageEnvelopeDto(Guid.NewGuid(), "type", payload, [], null), ct)).ExpectRight();
                return Either<Exception, Unit>.Right(Unit.Default);
            });
            result.ExpectRight();
        }

        await using var reading = root.CreateAsyncScope();
        var messages = await reading.ServiceProvider.GetRequiredService<IMessageOutbox>().GetMessagesToPublishAsync(10);
        messages.ExpectRight().Select(m => m.Payload).Should().Equal(published);
    }

    /// <summary>A table of the former mapping with six rows, the third of them published.</summary>
    private static async Task<Guid[]> CreateFormerTableAsync(Action<DbContextOptionsBuilder> provider, string schema, bool clustered, bool identityOrder)
    {
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        await using var old = new FormerContext(Options<FormerContext>(provider), schema, clustered);
        await old.Database.EnsureCreatedAsync();
        for (var i = 0; i < ids.Length; i++)
        {
            var row = new FormerOutboxMessage { MessageId = ids[i], Payload = $"p{i}", Status = i == 2 ? 1 : 0 };
            // SQL Server numbers the rows itself; SQLite cannot, so an application there had to.
            if (!identityOrder)
                row.Order = i + 1;
            old.OutboxMessages.Add(row);
            await old.SaveChangesAsync();
        }

        return ids;
    }

    private static async Task UpgradeAsync(Action<DbContextOptionsBuilder> upgraded, Action<DbContextOptionsBuilder> fresh, string schema,
        bool clustered, bool identityOrder, Func<DbContext, string, Task<List<string>>> describe)
    {
        var ids = await CreateFormerTableAsync(upgraded, schema, clustered, identityOrder);

        await using var context = new CurrentContext(Options<CurrentContext>(upgraded), schema, clustered);
        var migration = new MigrationBuilder(context.Database.ProviderName);
        migration.UpgradeNevoOutbox(schema, clustered);
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(migration.Operations, context.GetService<IDesignTimeModel>().Model);
        await context.GetService<IMigrationCommandExecutor>().ExecuteNonQueryAsync(commands, context.GetService<IRelationalConnection>());

        var rows = await context.OutboxMessages.AsNoTracking().OrderBy(m => m.Order).ToListAsync();
        rows.Select(r => r.MessageId).Should().Equal(ids);
        rows.Select(r => r.Status == OutboxMessage.OutboxMessageStatus.Published).Should().Equal(false, false, true, false, false, false);
        rows.Should().OnlyContain(r => r.Receiver == "" && r.Attempts == 0 && r.Deferrals == 0 && r.NextAttemptAt == null && r.LeaseId == null);

        var added = Message("new");
        context.OutboxMessages.Add(added);
        await context.SaveChangesAsync();
        var waiting = await new EntityFrameworkMessageOutbox(context).GetMessagesToPublishAsync(10);
        waiting.ExpectRight().Select(m => m.MessageId).Should().Equal(ids[0], ids[1], ids[3], ids[4], ids[5], added.MessageId);

        var shared = Guid.NewGuid();
        foreach (var receiver in new[] { "availability", "rooms" })
        {
            var row = Message("shared", shared);
            row.Receiver = receiver;
            context.OutboxMessages.Add(row);
        }
        await context.SaveChangesAsync();
        (await context.OutboxMessages.CountAsync(m => m.MessageId == shared)).Should().Be(2);

        await using var model = new CurrentContext(Options<CurrentContext>(fresh), schema, clustered);
        await model.Database.EnsureCreatedAsync();
        var expected = await describe(model, schema);
        expected.Should().NotBeEmpty();
        (await describe(context, schema)).Should().Equal(expected);
    }

    private static Task<List<string>> DescribeSqlite(DbContext context, string schema) => QueryAsync(context,
        """
        SELECT 'column', name, type, "notnull", dflt_value, pk FROM pragma_table_info('OutboxMessages') ORDER BY name
        """,
        """
        SELECT 'index', l.name, l."unique", l.origin, i.seqno, i.name
        FROM pragma_index_list('OutboxMessages') l, pragma_index_info(l.name) i ORDER BY l.name, i.seqno
        """);

    private static Task<List<string>> DescribeSqlServer(DbContext context, string schema) => QueryAsync(context,
        $"""
        SELECT 'column', c.name, TYPE_NAME(c.user_type_id), c.max_length, c.is_nullable, c.is_identity, OBJECT_DEFINITION(c.default_object_id)
        FROM sys.columns c WHERE c.object_id = OBJECT_ID('[{schema}].[OutboxMessages]') ORDER BY c.name
        """,
        $"""
        SELECT 'index', i.name, i.type_desc, i.is_primary_key, i.is_unique, ic.key_ordinal, c.name
        FROM sys.indexes i
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID('[{schema}].[OutboxMessages]') ORDER BY i.name, ic.key_ordinal
        """);

    private static async Task<List<string>> QueryAsync(DbContext context, params string[] queries)
    {
        var result = new List<string>();
        await context.Database.OpenConnectionAsync();
        foreach (var query in queries)
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = query;
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                result.Add(string.Join(" | ", values));
            }
        }

        return result;
    }

    private static OutboxMessage Message(string payload, Guid? id = null) => new(id ?? Guid.NewGuid(), payload, "type", "{}", null, 0);

    private static DbContextOptions<TContext> Options<TContext>(Action<DbContextOptionsBuilder> provider) where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        provider(builder);
        builder.ReplaceService<IModelCacheKeyFactory, LayoutCacheKeyFactory>();
        return builder.Options;
    }

    private interface ILayout
    {
        (string Schema, bool Clustered) Layout { get; }
    }

    private sealed class LayoutCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), (context as ILayout)?.Layout, designTime);
    }

    /// <summary>The mapping of the package and, for the clustered layout, the block of the guide.</summary>
    private sealed class CurrentContext(DbContextOptions<CurrentContext> options, string schema, bool clustered)
        : DbContext(options), IOutboxDbContext, ILayout
    {
        // The one dependency injection can build.
        public CurrentContext(DbContextOptions<CurrentContext> options) : this(options, "nEvo", false)
        {
        }

        public (string Schema, bool Clustered) Layout => (schema, clustered);

        public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyOutboxConfiguration(schema);
            if (!clustered)
                return;
            modelBuilder.Entity<OutboxMessage>(builder =>
            {
                builder.HasKey(x => new { x.MessageId, x.Receiver }).IsClustered(false);
                builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
            });
        }
    }

    /// <summary>A context of an application, with the migration of the guide in the assembly of the context.</summary>
    private sealed class ScriptedContext(DbContextOptions<ScriptedContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyOutboxConfiguration();
    }

    [DbContext(typeof(ScriptedContext))]
    [Migration("20260101000000_UpgradeOutbox")]
    private sealed class UpgradeOutbox : Migration
    {
        // A scaffolded migration describes its target model in a Designer file; here the context gives it.
        public override IModel TargetModel
        {
            get
            {
                using var context = new ScriptedContext(Options<ScriptedContext>(o => o.UseSqlite("Data Source=:memory:")));
                return context.GetService<IDesignTimeModel>().Model;
            }
        }

        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.UpgradeNevoOutbox();
    }

    private sealed class FormerOutboxMessage
    {
        public Guid MessageId { get; set; }
        public string Payload { get; set; } = "";
        public string MessageType { get; set; } = "type";
        public string Headers { get; set; } = "{}";
        public string? PartitionKey { get; set; }
        public int Partition { get; set; }
        public long Order { get; set; }
        public int Status { get; set; }
    }

    /// <summary>The mapping the package had before, with the former block of the guide for the clustered layout.</summary>
    private sealed class FormerContext(DbContextOptions<FormerContext> options, string schema, bool clustered) : DbContext(options), ILayout
    {
        public (string Schema, bool Clustered) Layout => (schema, clustered);

        public DbSet<FormerOutboxMessage> OutboxMessages => Set<FormerOutboxMessage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<FormerOutboxMessage>(builder =>
        {
            builder.ToTable("OutboxMessages", schema);
            builder.HasKey(x => x.MessageId);
            builder.Property(x => x.Order).ValueGeneratedOnAdd();
            builder.HasIndex(x => new { x.Status, x.Partition, x.Order });
            builder.HasIndex(x => new { x.Status, x.Order });
            builder.Property(x => x.MessageType).HasMaxLength(255).IsRequired();
            builder.Property(x => x.Payload).HasMaxLength(int.MaxValue).IsRequired();
            builder.Property(x => x.Headers).IsRequired();
            builder.Property(x => x.PartitionKey).HasMaxLength(255).IsRequired(false);
            if (!clustered)
                return;
            builder.HasKey(x => x.MessageId).IsClustered(false);
            builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
        });
    }
}

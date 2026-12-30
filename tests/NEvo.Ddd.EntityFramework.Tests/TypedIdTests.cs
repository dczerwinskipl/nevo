using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Metadata;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Ddd.EntityFramework.Tests;

public readonly record struct StayId(Guid Value) : ITypedId<StayId, Guid>
{
    public static StayId From(Guid value) => new(value);

    public static explicit operator Guid(StayId id) => id.Value;

    public override string ToString() => Value.ToString();
}

public readonly record struct HotelId(Guid Value) : ITypedId<HotelId, Guid>
{
    public static HotelId From(Guid value) => new(value);

    public static explicit operator Guid(HotelId id) => id.Value;

    public override string ToString() => Value.ToString();
}

public readonly record struct NightNo(int Value) : ITypedId<NightNo, int>
{
    public static NightNo From(int value) => new(value);

    public override string ToString() => Value.ToString();
}

public sealed class Stay
{
    public StayId Id { get; set; }

    public HotelId HotelId { get; set; }

    public HotelId? PreviousHotelId { get; set; }

    public NightNo Night { get; set; }

    public string Status { get; set; } = "new";
}

public sealed class StaysDb(DbContextOptions<StaysDb> options) : DbContext(options)
{
    public DbSet<Stay> Stays => Set<Stay>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.ConvertTypedIds(typeof(StaysDb).Assembly);

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyNevoAudit();
}

public static class HotelScopes
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}

public sealed class ManageStays : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("stays.manage", "Manage stays").InGroup("stays").ScopedBy(HotelScopes.Hotel);
}

/// <summary>AC17: typed ids are plain values to the database, authorization and audit.</summary>
public sealed class TypedIdTests : IAsyncLifetime
{
    private static readonly HotelId Mine = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly HotelId Other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Stay[] _stays =
    [
        new() { Id = new(Guid.Parse("00000000-0000-0000-0000-000000000003")), HotelId = Mine, Night = new(3) },
        new() { Id = new(Guid.Parse("00000000-0000-0000-0000-000000000001")), HotelId = Mine, Night = new(1), PreviousHotelId = Other },
        new() { Id = new(Guid.Parse("00000000-0000-0000-0000-000000000002")), HotelId = Other, Night = new(2) },
    ];

    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<StaysDb>(o => o.UseSqlite(_connection));
        services.AddEntityFrameworkTransactions<StaysDb>();
        services.AddNevoAudit(audit => audit.Configure(o => o.ApplicationContext = "tests")
            .AddEntityFrameworkLog<StaysDb>(log => log.RecordChangesOf<Stay>(c => c.IncludeValues())));
        services.AddSingleton<IScopeBindingProvider, Bindings>();
        services.AddSingleton<IAccessProvider, MyHotel>();
        services.AddNevoAuthorization(b => b.AddPermission<ManageStays>().AddEntityFrameworkQueries());
        _provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<StaysDb>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<AsyncServiceScope> Seeded()
    {
        await using (var scope = _provider.CreateAsyncScope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<StaysDb, Unit>("seed", (db, _) =>
            {
                db.AddRange(_stays);
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            });
            saved.Error().Should().BeNull();
        }

        return _provider.CreateAsyncScope();
    }

    [Fact]
    public async Task Query_TypedIds_SupportsEqualityContainsFindAndOrder()
    {
        // Arrange
        await using var scope = await Seeded();
        var db = scope.ServiceProvider.GetRequiredService<StaysDb>();
        var wanted = new[] { _stays[0].Id, _stays[1].Id };

        // Act
        var equal = await db.Stays.Where(s => s.HotelId == Other).Select(s => s.Night).ToListAsync();
        var contained = await db.Stays.Where(s => wanted.Contains(s.Id)).CountAsync();
        var found = await db.Stays.FindAsync(_stays[2].Id);
        var ordered = await db.Stays.OrderBy(s => s.Id).Select(s => s.Night).ToListAsync();
        var previous = await db.Stays.Where(s => s.PreviousHotelId == Other).Select(s => s.Night).SingleAsync();

        // Assert
        equal.Should().Equal(new NightNo(2));
        contained.Should().Be(2);
        found!.HotelId.Should().Be(Other);
        ordered.Should().Equal(new NightNo(1), new NightNo(2), new NightNo(3));
        previous.Should().Be(new NightNo(1));
    }

    [Theory]
    [InlineData(nameof(Stay.Id), typeof(Guid))]
    [InlineData(nameof(Stay.HotelId), typeof(Guid))]
    [InlineData(nameof(Stay.PreviousHotelId), typeof(Guid))]
    [InlineData(nameof(Stay.Night), typeof(int))]
    public async Task Model_TypedIdProperty_IsStoredAsItsPlainValue(string property, Type value)
    {
        // Arrange
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StaysDb>();

        // Act
        var converter = db.Model.FindEntityType(typeof(Stay))!.FindProperty(property)!.GetTypeMapping().Converter;

        // Assert
        converter!.ProviderClrType.Should().Be(value);
    }

    [Theory]
    [InlineData(typeof(RoomsDb), typeof(Room))]
    [InlineData(typeof(LedgerDb), typeof(Ledger))]
    public void Model_DomainEvents_AreIgnored(Type contextType, Type aggregate)
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddDbContext<RoomsDb>(o => o.UseSqlite(_connection));
        services.AddDbContext<LedgerDb>(o => o.UseSqlite(_connection));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // Act
        var model = ((DbContext)scope.ServiceProvider.GetRequiredService(contextType)).Model;

        // Assert
        var entity = model.FindEntityType(aggregate)!;
        ((IReadOnlyEntityType)entity).GetMembers().Select(member => member.Name)
            .Should().NotContain(nameof(IDomainEventSource.DomainEvents));
        model.GetEntityTypes().Should().NotContain(type => typeof(IDomainEvent).IsAssignableFrom(type.ClrType));
    }

    [Fact]
    public async Task Authorization_GuidCastOfATypedId_WorksInQueriesSingleChecksAndBulkUpdates()
    {
        // Arrange
        await using var scope = await Seeded();
        var db = scope.ServiceProvider.GetRequiredService<StaysDb>();
        using var frame = _provider.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));
        var request = scope.ServiceProvider.GetRequiredService<IAuthorizer>().For<ManageStays>();

        // Act
        var visible = await request.Query(db.Stays.AsNoTracking()).ToListAsync(default);
        var mine = await request.IsAllowedAsync(_stays[0], default);
        var other = await request.IsAllowedAsync(_stays[2], default);
        // A bulk update of a recorded entity needs an audited operation.
        var updated = 0;
        var operation = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<Unit>("close", async token =>
        {
            var bulk = await request.Query(db.Stays).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "done"), token);
            return bulk.Map(rows =>
            {
                updated = rows;
                scope.ServiceProvider.GetRequiredService<IAuditLog>().Record(new AuditEvent("stays.closed"));
                return Unit.Default;
            });
        });

        // Assert
        visible.Match(Right: rows => rows.Count, Left: e => throw e).Should().Be(2);
        mine.Match(Right: allowed => allowed, Left: e => throw e).Should().BeTrue();
        other.Match(Right: allowed => allowed, Left: e => throw e).Should().BeFalse();
        operation.Error().Should().BeNull();
        updated.Should().Be(2);
    }

    [Fact]
    public async Task Audit_TypedIds_AreRecordedAsPlainValues()
    {
        // Arrange
        await using var scope = await Seeded();

        // Act
        var records = await scope.ServiceProvider.GetRequiredService<StaysDb>().AuditRecords().ToListAsync();

        // Assert
        records.Select(r => r.Target).Should().BeEquivalentTo(_stays.Select(s => s.Id.Value.ToString()));
        var details = records.Single(r => r.Target == _stays[1].Id.Value.ToString()).Details;
        details.Should().Contain(Mine.Value.ToString()).And.Contain(Other.Value.ToString()).And.NotContain("Value =");
    }

    private sealed class Bindings : IScopeBindingProvider
    {
        public void Configure(ScopeBindingBuilder bindings)
            => bindings.For<Stay>().Dimension(HotelScopes.Hotel, s => (Guid)s.HotelId);
    }

    private sealed class MyHotel : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], [new Grant(
                ManageStays.Descriptor.Id,
                new Dictionary<string, ScopeConstraint>
                {
                    [HotelScopes.Hotel.Id] = new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string> { Mine.Value.ToString() })
                })], "test"));
    }
}

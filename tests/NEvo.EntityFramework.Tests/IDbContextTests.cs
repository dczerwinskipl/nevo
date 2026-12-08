namespace NEvo.EntityFramework.Tests;

public sealed class IDbContextTests : IDisposable
{
    private readonly SqliteInMemoryDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task PlainDbContextSubclassSatisfiesTheContract()
    {
        using (var context = CreateContext())
        {
            await context.Database.EnsureCreatedAsync();
            IDbContext dbContext = context;

            await dbContext.AddAsync(new Item { Id = 1, Name = "first" });
            dbContext.ChangeTracker.Entries().Should().ContainSingle();
            await dbContext.SaveChangesAsync();
        }

        using var readContext = CreateContext();
        IDbContext reader = readContext;
        var item = await reader.Set<Item>().SingleAsync();
        item.Name.Should().Be("first");
        reader.Database.IsRelational().Should().BeTrue();
    }

    [Fact]
    public void PackageDoesNotReferenceMessagingOrSqlServer()
    {
        var references = typeof(IDbContext).Assembly.GetReferencedAssemblies().Select(a => a.Name);

        references.Should().NotContain(name => name!.StartsWith("NEvo.Messaging") || name.Contains("SqlServer"));
    }

    private TestDbContext CreateContext() => new(_database.CreateOptions<TestDbContext>());

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options), IDbContext
    {
        public DbSet<Item> Items => Set<Item>();
    }

    private sealed class Item
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}

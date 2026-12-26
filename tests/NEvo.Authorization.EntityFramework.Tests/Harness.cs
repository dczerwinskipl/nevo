using NEvo.Authorization.Extensibility;
using System.Data.Common;
using System.Linq.Expressions;

using LanguageExt;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using FluentAssertions;

namespace NEvo.Authorization.EntityFramework.Tests;

public static class Scopes
{
    public static readonly ScopeDimension<Guid> Company = new("company");
}

public sealed class ReadInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(Scopes.Company);
}

public sealed class UpdateInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.update", "Update invoices").InGroup("invoices").ScopedBy(Scopes.Company);
}

public sealed class DeleteInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.delete", "Delete invoices").InGroup("invoices").ScopedBy(Scopes.Company);
}

public static class Ids
{
    public static readonly Guid A = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid B = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    public static readonly Guid Product5 = Guid.Parse("55555555-0000-0000-0000-000000000005");
}

public static class Helpers
{
    public static Guid CompanyOf(Invoice invoice) => invoice.CompanyId;
}

internal sealed class DelegateBindings(Action<ScopeBindingBuilder> configure) : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings) => configure(bindings);
}

internal static class BindingSets
{
    /// <summary>Scope by CompanyId; Read also has kind-2 conditions over a scalar and a navigation (null-sensitive).</summary>
    public static readonly Action<ScopeBindingBuilder> Basic = b => b.For<Invoice>()
        .Dimension(Scopes.Company, i => i.CompanyId)
        .Condition<ReadInvoices>((i, _) => i.Note != "secret" && i.Company!.Region != "restricted");

    public static readonly Action<ScopeBindingBuilder> AmountCondition = b => b.For<Invoice>()
        .Dimension(Scopes.Company, i => i.CompanyId)
        .Condition<UpdateInvoices>((i, _) => i.Amount < 1000);

    public static readonly Action<ScopeBindingBuilder> ByCompanyNavigation = b => b.For<Invoice>().Dimension(Scopes.Company, i => i.Company!.Id);

    public static readonly Action<ScopeBindingBuilder> ByRouting = b => b.For<Invoice>().Dimension(Scopes.Company, i => i.Routing!.CompanyId);

    public static readonly Action<ScopeBindingBuilder> ByParent = b => b.For<Invoice>().Dimension(Scopes.Company, i => i.Parent!.CompanyId);

    public static readonly Action<ScopeBindingBuilder> ByLines = b => b.For<Invoice>()
        .Dimension(Scopes.Company, i => i.CompanyId)
        .Condition<UpdateInvoices>((i, _) => i.Lines.Any(l => l.Product.CategoryId == 5));

    public static readonly Action<ScopeBindingBuilder> ByNumber = b => b.For<Invoice>()
        .Dimension(Scopes.Company, i => i.CompanyId)
        .Condition<UpdateInvoices>((i, _) => i.Number != "x");

    public static readonly Action<ScopeBindingBuilder> CircleSize = b => b.For<Circle>()
        .Dimension(Scopes.Company, c => c.OwnerId)
        .Condition<UpdateInvoices>((c, _) => c.Size > 0);

    public static readonly Action<ScopeBindingBuilder> ShapeChildCircleSize = b => b.For<Shape>()
        .Dimension(Scopes.Company, s => s.OwnerId)
        .Condition<UpdateInvoices>((s, _) => ((Circle)s.Child!).Size > 0);

    public static readonly Action<ScopeBindingBuilder> Whole = b => b.For<Invoice>().Dimension(Scopes.Company, i => Helpers.CompanyOf(i));

}

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class ControlledProvider : IAccessProvider
{
    private int _calls;

    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public int Calls => Volatile.Read(ref _calls);

    public Func<IReadOnlyList<Grant>> Grants { get; set; } = () => [];

    public bool Down { get; set; }

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (Down)
            return Task.FromResult<Either<Exception, AccessSource>>(new Exception("provider down"));
        return Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], Grants(), "r" + Calls));
    }
}

/// <summary>Records SQL, readers opened and disposed; can run a hook after a reader opened.</summary>
internal sealed class SqlRecorder : DbCommandInterceptor
{
    private int _opened;
    private int _disposed;

    public List<string> Commands { get; } = [];

    public int ReadersOpened => Volatile.Read(ref _opened);

    public int ReadersDisposed => Volatile.Read(ref _disposed);

    public Action? AfterReaderOpened { get; set; }

    public void Reset()
    {
        Commands.Clear();
        Volatile.Write(ref _opened, 0);
        Volatile.Write(ref _disposed, 0);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return new(result);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Interlocked.Increment(ref _opened);
        AfterReaderOpened?.Invoke();
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _opened);
        AfterReaderOpened?.Invoke();
        return new(result);
    }

    public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        Interlocked.Increment(ref _disposed);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return new(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }
}

/// <summary>One SQLite in-memory database, one EF context, the authorization services and the recorders.</summary>
internal sealed class EfHarness<TContext> : IDisposable
    where TContext : DbContext
{
    public static readonly Principal Anna = new(PrincipalKind.User, "anna");

    private readonly SqliteConnection _connection;

    public EfHarness(Action<ScopeBindingBuilder> bindings, bool createSchema = true, bool seed = true, bool withIdentity = true)
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder().UseSqlite(_connection).AddInterceptors(Sql).Options;
        Db = (TContext)Activator.CreateInstance(typeof(TContext), options)!;
        if (createSchema)
            Db.Database.EnsureCreated();
        if (createSchema && seed)
            Seed();

        Sql.Reset();
        Time = new FakeTime();
        Provider = new ControlledProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<IAccessProvider>(Provider);
        services.AddSingleton<IScopeBindingProvider>(new DelegateBindings(bindings));
        services.AddNevoAuthorization(b => b
            .AddPermission<ReadInvoices>().AddPermission<UpdateInvoices>().AddPermission<DeleteInvoices>()
            .AddEntityFrameworkQueries());
        Root = services.BuildServiceProvider();
        Scope = Root.CreateScope();
        Frame = withIdentity ? Frames.Begin(ExecutionIdentity.For(Anna)) : new NoFrame();
    }

    public TContext Db { get; }

    public SqlRecorder Sql { get; } = new();

    public FakeTime Time { get; }

    public ControlledProvider Provider { get; }

    public ServiceProvider Root { get; }

    public IServiceScope Scope { get; }

    public IDisposable Frame { get; }

    public IExecutionIdentityScope Frames => Root.GetRequiredService<IExecutionIdentityScope>();

    public IAuthorizer Authorizer => Scope.ServiceProvider.GetRequiredService<IAuthorizer>();

    public static Grant GrantFor<T>(params Guid[] companies) where T : IPermissionDefinition
        => new(T.Descriptor.Id, new Dictionary<string, ScopeConstraint>
        {
            [Scopes.Company.Id] = new ScopeConstraint.Values(companies.Select(g => g.ToString("D", System.Globalization.CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal))
        });

    public void Grant<T>(params Guid[] companies) where T : IPermissionDefinition
        => Provider.Grants = () => [GrantFor<T>(companies)];

    public async Task<PermissionAccess> AccessAsync<T>() where T : IPermissionDefinition
    {
        var access = await Authorizer.For<T>().GetAccessAsync(default);
        return access.Match(Right: a => a, Left: e => throw e);
    }

    public Invoice[] Invoices => Db.Set<Invoice>().AsNoTracking().OrderBy(i => i.Number).ToArray();

    private void Seed()
    {
        var product = new Product { Id = Ids.Product5, CategoryId = 5 };
        Db.AddRange(
            new Company { Id = Ids.A, Name = "A", Region = "ok" },
            new Company { Id = Ids.B, Name = "B", Region = "ok" },
            product);
        Db.SaveChanges();

        var a1 = Row(Ids.A, 10, "a1");
        a1.Lines.Add(new Line { Id = Guid.NewGuid(), ProductId = product.Id, Qty = 1 });
        Invoice[] rows = [a1, Row(Ids.A, 20, "a2"), Row(Ids.A, 30, "a3"), Row(Ids.B, 100, "b1"), Row(Ids.B, 200, "b2")];
        Db.AddRange(rows);
        foreach (var row in rows)
        {
            var entry = Db.Entry(row);
            if (entry.Metadata.FindProperty("CompanyKey") is not null)
                entry.Property("CompanyKey").CurrentValue = row.CompanyId;
        }

        Db.SaveChanges();
        Db.Add(new Flag { Id = Guid.NewGuid(), InvoiceId = a1.Id });
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        Sql.Commands.Clear();
    }

    private static Invoice Row(Guid company, int amount, string number)
        => new() { Id = Guid.NewGuid(), CompanyId = company, Amount = amount, Number = number };

    public void Dispose()
    {
        Frame.Dispose();
        Scope.Dispose();
        Root.Dispose();
        Db.Dispose();
        _connection.Dispose();
    }
}

internal sealed class NoFrame : IDisposable
{
    public void Dispose()
    {
    }
}

internal static class EitherAssert
{
    public static T Right<T>(this Either<Exception, T> either)
    {
        either.IsRight.Should().BeTrue(either.Match(Right: _ => "", Left: e => e.ToString()));
        return either.Match(Right: v => v, Left: _ => throw new InvalidOperationException());
    }

    public static Exception Left<T>(this Either<Exception, T> either)
    {
        either.IsLeft.Should().BeTrue("expected a Left");
        return either.Match(Right: _ => throw new InvalidOperationException(), Left: e => e);
    }
}

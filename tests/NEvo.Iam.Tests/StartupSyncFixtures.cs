using System.Data.Common;
using LanguageExt;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;

namespace NEvo.Iam.Tests;

public sealed class StartupExport : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.export", "Export invoices").InGroup("Invoices");
}

/// <summary>The same permission id with another descriptor: the changed descriptor of a newer version.</summary>
public sealed class StartupExportV2 : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.export", "Export invoices (v2)").InGroup("Invoices");
}

public sealed class StartupReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.view", "View reports").InGroup("Reports");
}

/// <summary>A permission whose display name is longer than the column: its insert fails on SQL Server.</summary>
public sealed class StartupTooLong : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("zz.too-long", new string('x', 500)).InGroup("Invoices");
}

/// <summary>A permission that sorts before <see cref="StartupTooLong"/>: planned in the same attempt, inserted first.</summary>
public sealed class StartupFirst : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("aa.first", "First").InGroup("Invoices");
}

internal enum StartupVersion
{
    /// <summary>The permissions <c>invoices.read</c>, <c>invoices.archive</c> and <c>invoices.export</c>; the template <c>accountant</c> grants <c>invoices.read</c>.</summary>
    V1,

    /// <summary>V1 with a changed export descriptor, the new permission <c>reports.view</c> and a changed template <c>accountant</c>.</summary>
    V2,

    /// <summary>V1 with only the export descriptor changed: no new permission and the same templates.</summary>
    Renamed
}

/// <summary>Holds every host at the first save of a kind until all of <c>parties</c> hosts have reached it. Never a delay.</summary>
internal sealed class SaveBarriers : SaveChangesInterceptor
{
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(120);
    private readonly List<Barrier> _barriers = [];

    public SaveBarriers HoldInserts<T>(int parties) where T : class
        => Hold(context => context.ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Added), parties);

    public SaveBarriers HoldUpdates<T>(int parties) where T : class
        => Hold(context => context.ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Modified), parties);

    private SaveBarriers Hold(Func<DbContext, bool> when, int parties)
    {
        _barriers.Add(new Barrier(when, parties));
        return this;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            foreach (var barrier in _barriers.Where(b => b.When(context)))
                await barrier.ArriveAsync(cancellationToken);
        }

        return result;
    }

    private sealed class Barrier(Func<DbContext, bool> when, int parties)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public Func<DbContext, bool> When { get; } = when;

        public async Task ArriveAsync(CancellationToken cancellationToken)
        {
            var arrival = Interlocked.Increment(ref _arrivals);
            if (arrival == parties)
                _released.TrySetResult();
            if (arrival <= parties)
                await _released.Task.WaitAsync(Hung, cancellationToken);
        }
    }
}

/// <summary>Runs an action once, right after the next transaction has rolled back completely.</summary>
internal sealed class AfterRollback : DbTransactionInterceptor
{
    private Func<Task>? _action;

    public void Arm(Func<Task> action) => Volatile.Write(ref _action, action);

    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
        => Interlocked.Exchange(ref _action, null)?.Invoke().GetAwaiter().GetResult();

    public override async Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _action, null) is { } action)
            await action();
    }
}

/// <summary>Fails the next commands that match, with the exception the test supplies.</summary>
internal sealed class FailCommands : DbCommandInterceptor
{
    private Func<string, bool>? _match;
    private Func<Exception>? _make;
    private int _remaining;

    public void Arm(Func<string, bool> match, Func<Exception> make, int times = 1)
    {
        _match = match;
        _make = make;
        Volatile.Write(ref _remaining, times);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Fault(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Fault(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    private void Fault(DbCommand command)
    {
        if (_match is null || !_match(command.CommandText))
            return;
        while (true)
        {
            var remaining = Volatile.Read(ref _remaining);
            if (remaining <= 0)
                return;
            if (Interlocked.CompareExchange(ref _remaining, remaining - 1, remaining) == remaining)
                throw _make!();
        }
    }
}

/// <summary>Throws a concurrency exception at every save that updates a catalog permission.</summary>
internal sealed class AlwaysConflictCatalogUpdates : SaveChangesInterceptor
{
    public bool Armed { get; set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Armed && eventData.Context!.ChangeTracker.Entries<CatalogPermission>().Any(e => e.State == EntityState.Modified))
            throw new DbUpdateConcurrencyException("Injected concurrency conflict.");
        return new(result);
    }
}

/// <summary>An IAM host on one database with the definitions of a version, started the way the application host starts it.</summary>
internal sealed class StartupHost : IAsyncDisposable
{
    private StartupHost(IamTestHost host) => Host = host;

    public IamTestHost Host { get; }

    public CapturingLogs Logs { get; } = new();

    /// <summary>The repeats this host logged (one Information entry per lost attempt).</summary>
    public int Repeats => Logs.Entries.Count(e => e.Level == LogLevel.Information && e.Message.Contains("lost attempt", StringComparison.Ordinal));

    public static StartupHost Create(
        StartupVersion version,
        string? sqlServer = null,
        string? path = null,
        bool bootstrap = true,
        Action<NevoAuthorizationBuilder>? permissions = null,
        Action<NEvo.Messaging.Transactions.TransactionalMessagingOptions>? messaging = null,
        params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var host = new IamTestHost(path, sqlServer).WithMessaging(messaging);
        var startup = new StartupHost(host);
        host.Services.AddSingleton<ILoggerProvider>(startup.Logs);
        host.Services.AddNevoAuthorization(a =>
        {
            a.UseNevoIam().AddPermission<TenantRead>().AddPermission<Archive>();
            if (version == StartupVersion.V1)
                a.AddPermission<StartupExport>();
            else
                a.AddPermission<StartupExportV2>();
            if (version == StartupVersion.V2)
                a.AddPermission<StartupReports>();

            permissions?.Invoke(a);
        });
        host.Interceptors.AddRange(interceptors);
        host.WithIam(
            iam => iam.AddRoleTemplate("accountant", "Accountant", r =>
            {
                r.Grants<TenantRead>();
                if (version == StartupVersion.V2)
                    r.Grants<Archive>();
            }),
            configuration: bootstrap
                ? IamTestHost.Configuration(("Iam:Bootstrap:AdministratorSubject", "user:root"), ("Iam:Bootstrap:Nonce", "first"))
                : IamTestHost.Configuration());
        host.Build();
        return startup;
    }

    /// <summary>The hosted services in their registration order: synchronization, then bootstrap.</summary>
    public async Task StartAsync()
    {
        foreach (var hosted in Host.Provider.GetServices<IHostedService>())
            await hosted.StartAsync(default);
    }

    public Task<Exception?> TryStartAsync() => TryAsync(StartAsync);

    public static async Task<Exception?> TryAsync(Func<Task> start)
    {
        try
        {
            await start();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    public List<T> Rows<T>() where T : class => Host.Read(db => db.Set<T>().AsNoTracking().ToList());

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    /// <summary>Writes a catalog row the way another host's committed insert leaves it (raw SQL, its own connection and transaction).</summary>
    public static async Task CommitCatalogRowAsync(string connectionString, string source, PermissionDescriptor descriptor)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO iam.CatalogPermissions (Source, PermissionId, DisplayName, [Group], Dimensions, DescriptorHash, Status, FirstSeenAt, UpdatedAt) " +
            "VALUES (@source, @id, @name, @group, '[]', @hash, 'Active', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())";
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@id", descriptor.Id.Value);
        command.Parameters.AddWithValue("@name", descriptor.DisplayName.Length > 400 ? descriptor.DisplayName[..400] : descriptor.DisplayName);
        command.Parameters.AddWithValue("@group", (object?)descriptor.Group ?? DBNull.Value);
        command.Parameters.AddWithValue("@hash", IamHashing.Hash(descriptor));
        await command.ExecuteNonQueryAsync();
    }
}

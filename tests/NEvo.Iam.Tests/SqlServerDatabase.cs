using Microsoft.Data.SqlClient;
using Microsoft.Win32;

namespace NEvo.Iam.Tests;

/// <summary>
/// The SQL Server of the <c>Category=SqlServer</c> tests: the one named by <c>NEVO_TEST_SQLSERVER</c>, otherwise LocalDB when it
/// is installed. With neither, those tests are skipped with the reason. A named server that cannot be reached is a failure.
/// </summary>
internal static class SqlServerTestServer
{
    public const string Variable = "NEVO_TEST_SQLSERVER";
    private const string LocalDb = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Encrypt=false;Connect Timeout=60";

    public static string? ConnectionString { get; } =
        Environment.GetEnvironmentVariable(Variable) is { } named && !string.IsNullOrWhiteSpace(named) ? named
        : LocalDbInstalled() ? LocalDb
        : null;

    public static string? SkipReason => ConnectionString is null
        ? $"No SQL Server: set {Variable} to a connection string of a server that may create databases, or install SQL Server LocalDB."
        : null;

    private static bool LocalDbInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using var versions = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions");
        return versions?.GetSubKeyNames().Length > 0;
    }
}

/// <summary>A new database for one test, dropped on dispose. Reusable by every test that needs hosts on one SQL Server database.</summary>
internal sealed class SqlServerDatabase : IAsyncDisposable
{
    private readonly string _name = $"nevo_iam_test_{Guid.NewGuid():N}";

    private SqlServerDatabase()
        => ConnectionString = new SqlConnectionStringBuilder(SqlServerTestServer.ConnectionString) { InitialCatalog = _name }.ConnectionString;

    public string ConnectionString { get; }

    public static async Task<SqlServerDatabase> CreateAsync(bool readCommittedSnapshot = false)
    {
        var database = new SqlServerDatabase();
        // Every CREATE DATABASE locks the database "model", and the server gives up when many wait for it (error 1807). So the
        // test processes create one database at a time. The lock ends with the connection.
        await ExecuteOnServerAsync(
            "EXEC sp_getapplock @Resource = 'nevo-tests-create-database', @LockMode = 'Exclusive', @LockOwner = 'Session', " +
            $"@LockTimeout = -1; CREATE DATABASE [{database._name}]");
        await ExecuteOnServerAsync(
            $"ALTER DATABASE [{database._name}] SET READ_COMMITTED_SNAPSHOT {(readCommittedSnapshot ? "ON" : "OFF")} WITH ROLLBACK IMMEDIATE");
        return database;
    }

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await ExecuteOnServerAsync($"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]");
    }

    private static async Task ExecuteOnServerAsync(string sql)
    {
        var builder = new SqlConnectionStringBuilder(SqlServerTestServer.ConnectionString) { InitialCatalog = "master", Pooling = false };
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // On a busy machine the server's file I/O, and the wait for the databases of other tests, take longer than the default
        // of 30 seconds.
        command.CommandTimeout = 300;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>A theory that is skipped, with the reason, when no SQL Server is available.</summary>
internal sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute() => Skip = SqlServerTestServer.SkipReason;
}

/// <summary>A fact that is skipped, with the reason, when no SQL Server is available.</summary>
internal sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute() => Skip = SqlServerTestServer.SkipReason;
}

using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace NEvo.Booking.Hosting;

/// <summary>
/// The database of a host: SQL Server, named by the connection string <see cref="ConnectionName"/>. All contexts of the host share
/// one connection and so one transaction. The tests replace this registration to run the same host on SQLite.
/// </summary>
public class BookingDatabase(IConfiguration configuration)
{
    public const string ConnectionName = "BookingSql";

    /// <summary>The transaction store of the host. It is named and it is the default, as the audit log needs.</summary>
    public const string StoreKey = "booking";

    public virtual DbConnection CreateConnection() => new SqlConnection(
        configuration.GetConnectionString(ConnectionName)
        ?? throw new InvalidOperationException($"The connection string '{ConnectionName}' is not configured."));

    /// <summary>Configures one context on the shared connection, with a migration history in its own schema.</summary>
    public virtual void Configure(DbContextOptionsBuilder options, DbConnection connection, string schema) =>
        options.UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", schema));

    /// <summary>Brings the tables of one context up to date.</summary>
    public virtual Task MigrateAsync(DbContext context, CancellationToken cancellationToken) =>
        context.Database.MigrateAsync(cancellationToken);
}

/// <summary>A context whose migrations run before the host starts.</summary>
internal sealed record MigratedContext(Type ContextType);

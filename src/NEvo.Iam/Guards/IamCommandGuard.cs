using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Iam.Operations;
using NEvo.Iam.Persistence;

namespace NEvo.Iam.Guards;

/// <summary>
/// Per-execution command enforcement on <see cref="IamDbContext"/> (architecture §7b). Runs for every execution, including
/// executions served from EF's query cache, and decides by <see cref="CommandEventData.CommandSource"/>:
/// <list type="bullet">
/// <item><c>ExecuteUpdate</c>/<c>ExecuteDelete</c>: allowed and attributed inside an execution scope; under the protocol scope
/// only for the active <see cref="IamProtocolOperation"/> whose tag starts the command (one execution); rejected otherwise and in
/// audit-only mode.</item>
/// <item>Raw SQL (<c>ExecuteSqlRaw</c>, <c>FromSqlQuery</c>) and unknown sources: always rejected.</item>
/// <item>Reads (<c>LinqQuery</c>), <c>Migrations</c> and <c>SaveChanges</c> (governed by <see cref="IamTransactionGuard"/>): allowed.</item>
/// </list>
/// A rejection throws before the command is sent.
/// </summary>
internal sealed class IamCommandGuard : DbCommandInterceptor
{
    public static readonly IamCommandGuard Instance = new();

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Check(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Check(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Check(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData);
        return ValueTask.FromResult(result);
    }

    private static void Check(DbCommand command, CommandEventData eventData)
    {
        if (eventData.Context is not IamDbContext iam)
            return;

        switch (eventData.CommandSource)
        {
            case CommandSource.LinqQuery:
            case CommandSource.Migrations:
            case CommandSource.SaveChanges:
            case CommandSource.ValueGenerator:
            case CommandSource.Scaffolding:
                return;
            case CommandSource.ExecuteUpdate:
            case CommandSource.ExecuteDelete:
                CheckBulk(iam, command);
                return;
            default:
                RejectRaw(iam, eventData.CommandSource);
                return;
        }
    }

    private static void CheckBulk(IamDbContext iam, DbCommand command)
    {
        if (iam.Mode == IamTransactionMode.AuditOnly)
            throw new IamTransactionGuaranteeException("Audit-only transactions reject ExecuteUpdate/ExecuteDelete.");

        if (iam.IsReadOnly)
            throw new IamTransactionRequiredException(
                "Read-only IamDbContext instances (IDbContextFactory<IamDbContext>) are never written.");

        if (command.CommandText.Contains(IamAuditModelContributor.TableName, StringComparison.Ordinal))
            throw new IamTransactionGuaranteeException("Audit records are append-only; bulk updates and deletes of them are rejected.");

        if (IamExecutionScope.FindFor(iam) is { } scope)
        {
            IamTransactionGuard.RequireCoordinatorTransaction(iam);
            scope.Entry.AddAttributedChanges(1);
            return;
        }

        if (IamProtocolScope.IsActive)
        {
            if (IamProtocolOperation.TryConsume(command.CommandText))
                return;

            throw new IamTransactionGuaranteeException(
                "Bulk DML under the protocol scope is allowed only for the active NEvo protocol store operation and its tagged command.");
        }

        throw new IamTransactionRequiredException(
            "ExecuteUpdate/ExecuteDelete on IAM entities needs an open IAM operation and a coordinator transaction.");
    }

    private static void RejectRaw(IamDbContext iam, CommandSource source)
    {
        var message = $"Raw or unknown SQL ({source}) is rejected on IamDbContext.";
        if (iam.Mode == IamTransactionMode.AuditOnly || IamExecutionScope.FindFor(iam) is not null || IamProtocolScope.IsActive)
            throw new IamTransactionGuaranteeException(message);

        throw new IamTransactionRequiredException(message);
    }
}

/// <summary>
/// Exempt runtime protocol state (an <see cref="AsyncLocal{T}"/> flag). Inside it, <c>SaveChanges</c> may write only entity
/// types annotated as protocol state; bulk DML additionally needs an <see cref="IamProtocolOperation"/>.
/// </summary>
internal static class IamProtocolScope
{
    private static readonly AsyncLocal<bool> Active = new();

    public static bool IsActive => Active.Value;

    public static IDisposable Begin()
    {
        var previous = Active.Value;
        Active.Value = true;
        return new Restore(() => Active.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                restore();
        }
    }
}

/// <summary>
/// One supported protocol bulk operation, bound to its target: permits exactly one command execution whose text starts
/// with the constant tag <c>nevo-iam:protocol:&lt;operation&gt;:&lt;table&gt;</c> (rendered by EF as a leading SQL comment).
/// </summary>
internal sealed class IamProtocolOperation : IDisposable
{
    private static readonly AsyncLocal<IamProtocolOperation?> Current = new();

    private readonly IamProtocolOperation? _previous;
    private int _used;
    private int _disposed;

    private IamProtocolOperation(string operation, string table)
    {
        Tag = TagFor(operation, table);
        _previous = Current.Value;
    }

    /// <summary>The tag the store method passes to <c>TagWith</c>.</summary>
    public string Tag { get; }

    public static string TagFor(string operation, string table) => $"nevo-iam:protocol:{operation}:{table}";

    public static IamProtocolOperation Begin(string operation, string table)
    {
        var permit = new IamProtocolOperation(operation, table);
        Current.Value = permit;
        return permit;
    }

    internal static bool TryConsume(string commandText)
    {
        if (Current.Value is not { } permit || Volatile.Read(ref permit._disposed) != 0)
            return false;

        var prefix = "-- " + permit.Tag;
        if (!commandText.StartsWith(prefix, StringComparison.Ordinal)
            || commandText.Length == prefix.Length
            || commandText[prefix.Length] is not ('\r' or '\n'))
            return false;

        return Interlocked.Exchange(ref permit._used, 1) == 0;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && ReferenceEquals(Current.Value, this))
            Current.Value = _previous;
    }
}

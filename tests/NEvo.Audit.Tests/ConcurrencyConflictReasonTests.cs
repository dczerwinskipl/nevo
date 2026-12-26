using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.Extensibility;
using NEvo.Transactions;

namespace NEvo.Audit.Tests;

/// <summary>A lost conflict has the reason <c>concurrency-conflict</c>; other failures keep theirs.</summary>
public sealed class ConcurrencyConflictReasonTests
{
    private const string Conflict = "concurrency-conflict";

    public static TheoryData<Exception, string, string> Errors => new()
    {
        { new ConcurrencyConflictException(), Conflict, nameof(ConcurrencyConflictException) },
        { new ConcurrencyConflictException(innerException: new DbUpdateConcurrencyException()), Conflict, nameof(DbUpdateConcurrencyException) },
        { new AggregateException(new ConcurrencyConflictException(innerException: new DbUpdateConcurrencyException())), Conflict, nameof(DbUpdateConcurrencyException) },
        { new DbUpdateConcurrencyException(), Conflict, nameof(DbUpdateConcurrencyException) },
        { new RoomConflictException(new TimeoutException()), Conflict, nameof(RoomConflictException) },
        { new CodedConflictException(), "room-taken", nameof(CodedConflictException) },
        { new ConcurrencyConflictException(innerException: new UnauthorizedAccessException()), Conflict, nameof(UnauthorizedAccessException) },
        { new DbUpdateException(), "database-error", nameof(DbUpdateException) },
        { new InvalidOperationException(), "error", nameof(InvalidOperationException) }
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task AFailure_HasTheReasonAndTheErrorName(Exception error, string reason, string name)
    {
        var failure = await Fail(error, recordWriteFailed: false);

        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.ReasonCode.Should().Be(reason);
        failure.Details!["error"].Should().Be(name);
    }

    [Fact]
    public async Task AConflictInASaveWithAuditRows_IsStillAConflict()
    {
        var general = await Fail(new ConcurrencyConflictException(innerException: new DbUpdateConcurrencyException()), recordWriteFailed: true);
        var store = await Fail(new DbUpdateConcurrencyException(), recordWriteFailed: true);

        general.ReasonCode.Should().Be(Conflict);
        store.ReasonCode.Should().Be(Conflict);
    }

    [Fact]
    public async Task AnotherFailedWriteOfAuditRows_StaysAuditWriteFailed()
        => (await Fail(new DbUpdateException(), recordWriteFailed: true)).ReasonCode.Should().Be("audit-write-failed");

    private static async Task<AuditFailure> Fail(Exception error, bool recordWriteFailed)
    {
        await using var host = new MemoryHost();
        await using var scope = host.Scope();
        var sink = scope.ServiceProvider.GetRequiredService<IAuditChangeSink>();

        await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<Unit>("op", _ =>
        {
            if (recordWriteFailed)
                sink.MarkRecordWriteFailed(MemoryHost.Key);
            return Task.FromResult(Left<Exception, Unit>(error));
        });

        return host.Db.Failures.Should().ContainSingle().Subject;
    }

    // Stand-ins for the EF Core exceptions: the classifier knows them by name, and NEvo.Audit has no EF Core reference.
    private sealed class DbUpdateException : Exception;

    private sealed class DbUpdateConcurrencyException : Exception;

    private sealed class RoomConflictException(Exception cause) : ConcurrencyConflictException(innerException: cause);

    private sealed class CodedConflictException : ConcurrencyConflictException, IAuditReasonCode
    {
        public string AuditReasonCode => "room-taken";
    }
}

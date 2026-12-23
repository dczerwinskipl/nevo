using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NEvo.Audit.Extensibility;
using NEvo.Audit.Internal;
using NEvo.Authorization;
using NEvo.Transactions;

namespace NEvo.Audit.Tests;

/// <summary>Rules 1–8, the final view under retry (A8), executor rows (A16), failure-write errors and the health signal (A10).</summary>
public sealed class AuditRuntimeTests
{
    private static Task<Either<Exception, Unit>> Done() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    private static Task<Either<Exception, Unit>> Fail(Exception e) => Task.FromResult(Left<Exception, Unit>(e));

    private static async Task<Either<Exception, Unit>> Run(MemoryHost host, string operation, Func<IAuditLog, Task<Either<Exception, Unit>>> work, TransactionPolicy? policy = null)
    {
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        return await executor.ExecuteAsync<IAuditLog, Unit>(operation, policy ?? TransactionPolicy.Required, (log, _) => work(log));
    }

    [Fact]
    public async Task Rule4_CommittedSuccess_KeepsItsRecordAndWritesNoFailure()
    {
        await using var host = new MemoryHost();
        var result = await Run(host, "op", log => { log.Record(new AuditEvent("thing.done", "t1")); return Done(); });

        result.Should().BeRight();
        var record = host.Db.Committed.Should().ContainSingle().Subject;
        record.Event.Action.Should().Be("thing.done");
        record.Operation.Operation.Should().Be("op");
        record.Metadata.ApplicationContext.Should().Be("unit");
        host.Db.Failures.Should().BeEmpty();
    }

    [Fact]
    public async Task Rule6_RolledBackOwnFailure_WritesOneFailedRecordWithTheErrorKindOnly()
    {
        await using var host = new MemoryHost();
        var result = await Run(host, "op", log => { log.Record(new AuditEvent("x")); return Fail(new InvalidOperationException("secret detail")); });

        result.Should().BeLeft();
        host.Db.Committed.Should().BeEmpty();
        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.ReasonCode.Should().Be("error");
        failure.Details.Should().ContainKey("error").WhoseValue.Should().Be("InvalidOperationException");
        failure.Details!.Values.Should().NotContain(v => v.Contains("secret"));
    }

    [Fact]
    public async Task Rule2_ADenial_WritesDeniedWithPermissionDenied()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new PermissionDeniedException(PermissionId.Parse("things.write"))));

        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Denied);
        failure.ReasonCode.Should().Be("permission-denied");
    }

    [Fact]
    public async Task Rule2_AnUnavailableIdentity_WritesDeniedWithItsOwnReason()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new IdentityUnavailableException("none")));

        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Denied);
        failure.ReasonCode.Should().Be("identity-unavailable");
    }

    [Fact]
    public async Task Rule5_CancellationBeforeCommit_IsNotAFailureToAudit()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new OperationCanceledException()));

        host.Db.Failures.Should().BeEmpty();
        host.Db.Committed.Should().BeEmpty();
    }

    [Fact]
    public async Task AReasonCodeOnTheException_WinsOverTheBuiltInReasons()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new CodedException()));

        host.Db.Failures.Should().ContainSingle().Which.ReasonCode.Should().Be("quota-exceeded");
    }

    [Fact]
    public async Task Completeness_AnAttributedChangeWithoutARecord_FailsWithAuditRecordMissing()
    {
        await using var host = new MemoryHost();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var sink = scope.ServiceProvider.GetRequiredService<IAuditChangeSink>();

        var result = await executor.ExecuteAsync<Unit>("op", _ =>
        {
            sink.Attribute(MemoryHost.Key, 1).Should().BeTrue();
            return Done();
        });

        result.LeftOrNull().Should().BeOfType<AuditRecordMissingException>();
        host.Db.Failures.Should().ContainSingle().Which.ReasonCode.Should().Be("audit-missing");
    }

    [Fact]
    public async Task Completeness_IsNotRequiredWhenTheStoreOptsOut()
    {
        await using var host = new MemoryHost(requireRecords: false);
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var sink = scope.ServiceProvider.GetRequiredService<IAuditChangeSink>();

        var result = await executor.ExecuteAsync<Unit>("op", _ => { sink.Attribute(MemoryHost.Key, 1); return Done(); });

        result.Should().BeRight();
        host.Db.Failures.Should().BeEmpty();
    }

    [Fact]
    public async Task A8_ARetriedAttempt_LeavesExactlyOneRecordAndNoFailureForTheReplacedAttempt()
    {
        await using var host = new MemoryHost();
        var attempts = 0;
        var result = await Run(host, "op", log =>
        {
            log.Record(new AuditEvent("attempt.done"));
            return ++attempts == 1 ? Fail(new TimeoutException("transient")) : Done();
        }, new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled));

        result.Should().BeRight();
        attempts.Should().Be(2);
        host.Db.Committed.Should().ContainSingle();
        host.Db.Failures.Should().BeEmpty();
    }

    [Fact]
    public async Task A8_ExhaustedRetries_WriteOneFailureForTheFinalAttemptOnly()
    {
        await using var host = new MemoryHost(o => o.Retry.MaxRetryAttempts = 2);
        var attempts = 0;
        var result = await Run(host, "op", _ =>
        {
            attempts++;
            return Fail(new TimeoutException("transient"));
        }, new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled));

        result.Should().BeLeft();
        attempts.Should().BeGreaterThan(1);
        host.Db.Failures.Should().ContainSingle().Which.ReasonCode.Should().Be("timeout");
    }

    [Fact]
    public async Task A16_ExecutorCall_RejectsSupportsAndSuppressSynchronously()
    {
        await using var host = new MemoryHost();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        Action supports = () => _ = executor.ExecuteAsync<Unit>("op", TransactionPolicy.Supports, _ => Done());
        Action suppress = () => _ = executor.ExecuteAsync<Unit>("op", TransactionPolicy.Suppress, _ => Done());
        supports.Should().Throw<ArgumentException>();
        suppress.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task A16_ARecordOutsideAnOperation_Throws()
    {
        await using var host = new MemoryHost();
        await using var scope = host.Scope();
        var log = scope.ServiceProvider.GetRequiredService<IAuditLog>();

        log.Current.IsNone.Should().BeTrue();
        var record = () => log.Record(new AuditEvent("x"));
        record.Should().Throw<AuditOperationRequiredException>();
    }

    [Fact]
    public async Task Redaction_RemovesSensitiveDetailValuesBeforeTheStoreSeesThem()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", log =>
        {
            log.Record(new AuditEvent("x", Details: new Dictionary<string, string> { ["password"] = "hunter2", ["name"] = "visible" }));
            return Done();
        });

        var details = host.Db.Committed.Single().Event.Details!;
        details["password"].Should().Be(AuditRedaction.Redacted);
        details["name"].Should().Be("visible");
    }

    [Fact]
    public async Task A10_AFailingFailureWrite_CountsTheErrorAndMarksTheCheckDegraded()
    {
        await using var host = new MemoryHost();
        var measured = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "NEvo.Audit" && instrument.Name == "nevo.audit.failure_write_errors")
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref measured, value));
        listener.Start();

        var check = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<NevoAuditHealthCheck>(host.Provider);
        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);

        host.Db.FailEveryFailureWrite = true;
        var result = await Run(host, "op", _ => Fail(new InvalidOperationException("boom")));

        result.Should().BeLeft();
        host.Db.Failures.Should().BeEmpty();
        measured.Should().BeGreaterThan(0);
        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Degraded);

        host.Db.FailEveryFailureWrite = false;
        await Run(host, "op", _ => Fail(new InvalidOperationException("boom")));
        host.Db.Failures.Should().ContainSingle();
        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task FailureDetails_AreAddedNextToTheFrameworkKeysAndRedactedByKey()
    {
        await using var host = new MemoryHost();
        var result = await Run(host, "op", _ => Fail(new DetailedException(new Dictionary<string, string>
        {
            ["offending"] = "things.write",
            ["api-token"] = "t0k3n",
            ["error"] = "forged",
            [" "] = "blank key"
        })));

        result.LeftOrNull().Should().BeOfType<DetailedException>("the caller keeps the original Left");
        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.ReasonCode.Should().Be("detailed");
        failure.Details.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["error"] = nameof(DetailedException),
            ["offending"] = "things.write",
            ["api-token"] = AuditRedaction.Redacted
        });
        failure.Details!.Values.Should().NotContain(v => v.Contains("secret message"), "the exception message is never serialized");
    }

    [Fact]
    public async Task FailureDetails_OfAWrappedExceptionAreFoundAndTheFirstSupplierInTheChainWins()
    {
        await using var host = new MemoryHost();
        var inner = new DetailedException(new Dictionary<string, string> { ["source"] = "inner" });
        var outer = new DetailedException(new Dictionary<string, string> { ["source"] = "outer" }, inner);
        await Run(host, "op", _ => Fail(new InvalidOperationException("wrapper", outer)));
        await Run(host, "op", _ => Fail(new InvalidOperationException("wrapper", inner)));

        host.Db.Failures.Should().HaveCount(2);
        host.Db.Failures[0].Details!["source"].Should().Be("outer");
        host.Db.Failures[1].Details!["source"].Should().Be("inner");
        host.Db.Failures.Should().OnlyContain(f => f.Details!["error"] == nameof(InvalidOperationException) && f.ReasonCode == "detailed");
    }

    [Fact]
    public async Task FailureDetails_AThrowingSupplierKeepsTheFrameworkDetailsAndTheRecord()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new ThrowingDetailsException()));

        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.Details.Should().BeEquivalentTo(new Dictionary<string, string> { ["error"] = nameof(ThrowingDetailsException) });
    }

    [Fact]
    public async Task FailureDetails_DoNotChangeTheDeniedClassification()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new DetailedDenial()));

        var failure = host.Db.Failures.Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Denied);
        failure.ReasonCode.Should().Be("permission-denied");
        failure.Details!["permission"].Should().Be("things.write");
    }

    [Fact]
    public async Task WithoutASupplier_TheDetailsAreTheErrorKindOnly()
    {
        await using var host = new MemoryHost();
        await Run(host, "op", _ => Fail(new CodedException()));

        host.Db.Failures.Should().ContainSingle().Which.Details.Should().BeEquivalentTo(new Dictionary<string, string> { ["error"] = nameof(CodedException) });
    }

    private sealed class CodedException : Exception, IAuditReasonCode
    {
        public string AuditReasonCode => "quota-exceeded";
    }

    private sealed class DetailedException(IReadOnlyDictionary<string, string> details, Exception? inner = null)
        : Exception("secret message", inner), IAuditReasonCode, IAuditFailureDetails
    {
        public string AuditReasonCode => "detailed";

        public IReadOnlyDictionary<string, string> AuditFailureDetails => details;
    }

    private sealed class ThrowingDetailsException : Exception, IAuditFailureDetails
    {
        public IReadOnlyDictionary<string, string> AuditFailureDetails => throw new InvalidOperationException("broken supplier");
    }

    private sealed class DetailedDenial() : UnauthorizedAccessException("denied"), IAuditFailureDetails
    {
        public IReadOnlyDictionary<string, string> AuditFailureDetails { get; } = new Dictionary<string, string> { ["permission"] = "things.write" };
    }
}

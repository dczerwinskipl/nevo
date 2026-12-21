using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Audit;
using NEvo.Iam.Persistence;
using static NEvo.Iam.Tests.TestHandlers;

namespace NEvo.Iam.Tests;

/// <summary>Failure-only persistence, audit-only mode, no recursion and failure-audit monitoring (T18).</summary>
public sealed class FailureAuditWriterTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();
    private readonly CapturingLoggerProvider _logs = new();

    public Task InitializeAsync()
    {
        _host.Services.AddSingleton<ILoggerProvider>(_logs);
        _host.Services.AddNevoAuthorization(a => a.UseLocalRoles(_ => { }));
        _host.WithMessaging().WithIam().Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static IamFailureAuditEntry Entry(IamAuditOutcome outcome, Guid? id = null) => new(
        id ?? Guid.NewGuid(), null, "test.failure", outcome, "test", new SubjectRef("user", "alice"), "role:r1",
        null, "corr-1", null, "tests", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null);

    [Fact]
    public async Task T18_DeniedOperationLeavesExactlyTheFailureRecordWithTheCapturedActor()
    {
        Guid id = default;
        await using var scope = _host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "alice"))))
        {
            var result = await scope.ServiceProvider.GetRequiredService<IIamOperations>().RunAsync<Unit>("test.denied", (op, _) =>
            {
                id = op.OperationId;
                return Fail(new PermissionDeniedException(PermissionId.Parse("iam.roles.manage")));
            }, default);

            result.IsLeft.Should().BeTrue();
            result.IfLeft(e => e.Should().BeOfType<PermissionDeniedException>());
        }

        _host.Roles().Should().BeEmpty();
        var record = _host.Audits().Should().ContainSingle().Subject;
        record.Should().Match<IamAuditRecordEntity>(r =>
            r.OperationId == id && r.Outcome == IamAuditOutcome.Denied && r.ReasonCode == "permission-denied"
            && r.ActorKind == "user" && r.ActorId == "alice" && r.Operation == "test.denied" && r.ApplicationContext == "tests");
    }

    [Fact]
    public async Task T18_AuditOnlyModeRejectsEverythingButAddedFailureRecords()
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "x" });
        var before = _host.Audits().Count;

        async Task<Either<Exception, Unit>> AuditOnly(Func<IamDbContext, CancellationToken, Task> write)
        {
            await using var scope = _host.Scope();
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            db.Mode = IamTransactionMode.AuditOnly;
            return await scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>().ExecuteInTransactionAsync(
                new EfTransactionOptions(StoreKey: IamPersistence.StoreKey),
                async (_, token) =>
                {
                    await write(db, token);
                    return Unit.Default;
                });
        }

        var addRole = await AuditOnly(async (db, token) =>
        {
            db.Add(new TestRole { Id = "r2", Name = "x" });
            await db.SaveChangesAsync(token);
        });
        var modifyAudit = await AuditOnly(async (db, token) =>
        {
            (await db.Set<IamAuditRecordEntity>().FirstAsync(token)).ReasonCode = "tampered";
            await db.SaveChangesAsync(token);
        });
        var executeDelete = await AuditOnly(async (db, token) => await db.Set<TestRole>().ExecuteDeleteAsync(token));
        var successRecord = await AuditOnly(async (db, token) =>
        {
            db.Add(new IamAuditRecordEntity { Id = Guid.NewGuid(), OperationId = Guid.NewGuid(), Operation = "x", Outcome = IamAuditOutcome.Succeeded });
            await db.SaveChangesAsync(token);
        });

        foreach (var result in new[] { addRole, modifyAudit, executeDelete, successRecord })
        {
            result.IsLeft.Should().BeTrue();
            result.IfLeft(e => e.Should().BeOfType<IamTransactionGuaranteeException>());
        }

        _host.Roles().Select(r => r.Id).Should().Equal("r1");
        _host.Audits().Should().HaveCount(before).And.NotContain(a => a.ReasonCode == "tampered");
    }

    [Fact]
    public async Task T18_FaultingFailureWriteIsObservableAndProducesNoSecondRecord()
    {
        var measurements = new ConcurrentQueue<long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == IamAuditTelemetry.MeterName && instrument.Name == "nevo.iam.audit.failure_write_errors")
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => measurements.Enqueue(value));
        listener.Start();

        _host.Faults.FailAuditInserts();
        var result = await _host.Dispatch(new Work(s =>
        {
            s.AddRole("r1");
            return Fail(new ValidationException("rejected"));
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<ValidationException>("the caller receives the original Left unchanged"));
        _host.Audits().Should().BeEmpty("the failed failure write is not retried and never audited itself");
        _host.Roles().Should().BeEmpty();
        measurements.Sum().Should().BeGreaterThanOrEqualTo(1, "the meter is process-wide; other test classes may add to it");
        _logs.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("test.work") && e.Message.Contains("IAM failure audit write failed"));

        var health = await _host.Provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        health.Entries["nevo-iam-audit"].Status.Should().Be(HealthStatus.Degraded);

        (await _host.Provider.GetRequiredService<IIamFailureAuditWriter>().RecordAsync(Entry(IamAuditOutcome.Failed))).IsRight.Should().BeTrue();
        health = await _host.Provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        health.Entries["nevo-iam-audit"].Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task OutcomeUnknownWritesNothingWhenTheSuccessRecordOfThatOperationExists()
    {
        Guid committed = default;
        await using (var scope = _host.Scope())
        {
            (await scope.ServiceProvider.GetRequiredService<IIamOperations>().RunAsync<Unit>("test.committed", (op, _) =>
            {
                committed = op.OperationId;
                scope.ServiceProvider.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "r1", Name = "x" });
                scope.ServiceProvider.GetRequiredService<IIamAuditWriter>().Record(new IamAuditRecord("P", IamAuditOutcome.Succeeded, null, null, null, null));
                return Ok();
            }, default)).IsRight.Should().BeTrue();
        }

        var writer = _host.Provider.GetRequiredService<IIamFailureAuditWriter>();
        (await writer.RecordAsync(Entry(IamAuditOutcome.OutcomeUnknown, committed))).IsRight.Should().BeTrue();
        var missing = Guid.NewGuid();
        (await writer.RecordAsync(Entry(IamAuditOutcome.OutcomeUnknown, missing))).IsRight.Should().BeTrue();

        _host.Failures().Select(f => f.OperationId).Should().Equal(missing);
    }

    [Fact]
    public async Task FailureWriterRejectsSuccessOutcomes()
    {
        var result = await _host.Provider.GetRequiredService<IIamFailureAuditWriter>().RecordAsync(Entry(IamAuditOutcome.Succeeded));
        result.IsLeft.Should().BeTrue();
        _host.Audits().Should().BeEmpty();
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => owner.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}

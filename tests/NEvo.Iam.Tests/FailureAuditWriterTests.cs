using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Audit.Extensibility;
using NEvo.Audit.Internal;
using NEvo.Authorization;
using NEvo.Transactions;
using static NEvo.Iam.Tests.TestHandlers;

namespace NEvo.Iam.Tests;

/// <summary>Failure-only persistence in schema <c>iam</c>, no recursion and failure-audit monitoring on store <c>nevo-iam</c> (T18).</summary>
public sealed class FailureAuditWriterTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();
    private readonly CapturingLoggerProvider _logs = new();

    public Task InitializeAsync()
    {
        _host.Services.AddSingleton<ILoggerProvider>(_logs);
        _host.Services.AddNevoAuthorization(a => a.UseLocalRoles(_ => { }));
        _host.WithMessaging().WithIam();
        _host.Services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);
        _host.Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static AuditFailure Failure(AuditOutcome outcome, Guid? id = null) => new(
        id ?? Guid.NewGuid(), null, "test.failure", outcome, "test", "role:r1",
        new AuditMetadata(new Principal(PrincipalKind.User, "alice"), null, "corr-1", null, "tests", DateTimeOffset.UtcNow),
        DateTimeOffset.UtcNow, null);

    private async Task<Either<Exception, Unit>> WriteFailure(AuditFailure failure)
    {
        await using var scope = _host.Scope();
        var store = scope.ServiceProvider.GetServices<IAuditStore>().Single(s => s.StoreKey == IamPersistence.StoreKey);
        return await store.WriteFailureAsync(failure, CancellationToken.None);
    }

    [Fact]
    public async Task T18_DeniedOperationLeavesExactlyTheFinalOutcomeRecordWithTheCapturedActor()
    {
        Guid id = default;
        await using var scope = _host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "alice"))))
        {
            var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
                "test.denied", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
                {
                    id = inner.GetRequiredService<IAuditLog>().Current.Match(c => c.OperationId, () => Guid.Empty);
                    return Fail(new PermissionDeniedException(PermissionId.Parse("iam.roles.manage")));
                });

            result.IsLeft.Should().BeTrue();
            result.IfLeft(e => e.Should().BeOfType<PermissionDeniedException>());
        }

        _host.Roles().Should().BeEmpty();
        var record = _host.Audits().Should().ContainSingle().Subject;
        record.Should().Match<AuditRecord>(r =>
            r.OperationId == id && r.Outcome == AuditOutcome.Denied && r.ReasonCode == "permission-denied" && r.Source == AuditRecordSource.FinalOutcome
            && r.ActorKind == "user" && r.ActorId == "alice" && r.Operation == "test.denied" && r.ApplicationContext == "tests");
        _host.Read(db => db.Model.FindEntityType(typeof(AuditRecord))!.GetSchema()).Should().Be("iam");
    }

    [Fact]
    public async Task T18_FaultingFailureWriteIsObservableAndProducesNoSecondRecord()
    {
        var measurements = new ConcurrentQueue<long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "NEvo.Audit" && instrument.Name == "nevo.audit.failure_write_errors")
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (tags.ToArray().Any(t => t.Key == "store" && Equals(t.Value, IamPersistence.StoreKey)))
                measurements.Enqueue(value);
        });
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
        _logs.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("test.work") && e.Message.Contains("Audit failure write failed"));

        var health = await _host.Provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        health.Entries["nevo-audit"].Status.Should().Be(HealthStatus.Degraded);

        // A later failure write on the store succeeds: the check recovers.
        (await _host.Dispatch(new Work(_ => Fail(new ValidationException("again"))))).IsLeft.Should().BeTrue();
        _host.Failures().Should().ContainSingle();
        health = await _host.Provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        health.Entries["nevo-audit"].Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task OutcomeUnknownWritesNothingWhenTheSuccessRecordOfThatOperationExists()
    {
        Guid committed = default;
        await using (var scope = _host.Scope())
        {
            (await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
                "test.committed", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
                {
                    var log = inner.GetRequiredService<IAuditLog>();
                    committed = log.Current.Match(c => c.OperationId, () => Guid.Empty);
                    inner.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "r1", Name = "x" });
                    log.Record(new AuditEvent("P"));
                    return Ok();
                })).IsRight.Should().BeTrue();
        }

        (await WriteFailure(Failure(AuditOutcome.OutcomeUnknown, committed))).IsRight.Should().BeTrue();
        var missing = Guid.NewGuid();
        (await WriteFailure(Failure(AuditOutcome.OutcomeUnknown, missing))).IsRight.Should().BeTrue();

        _host.Failures().Select(f => f.OperationId).Should().Equal(missing);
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

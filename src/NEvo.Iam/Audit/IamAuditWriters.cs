using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using NEvo.Iam.Guards;
using NEvo.Iam.Operations;
using NEvo.Iam.Outcomes;
using NEvo.Iam.Persistence;

namespace NEvo.Iam.Audit;

/// <summary>Success-path writer: adds the record to the current operation's <see cref="IamDbContext"/>.</summary>
internal sealed class IamAuditWriter(TimeProvider timeProvider, IExecutionScopeAccessor accessor) : IIamAuditWriter
{
    private readonly TimeProvider _time = Check.Null(timeProvider);
    private readonly IExecutionScopeAccessor _accessor = Check.Null(accessor);

    public void Record(IamAuditRecord record)
    {
        Check.Null(record);
        var entry = IamScopes.Innermost(_accessor)
            ?? throw new IamTransactionRequiredException("An IAM audit record needs an open IAM operation.");
        var context = entry.Context!;
        if (context.Mode == IamTransactionMode.AuditOnly)
            throw new IamTransactionGuaranteeException("Success audit records cannot be written in an audit-only transaction.");

        IamTransactionGuard.RequireCoordinatorTransaction(context);

        var actor = record.Actor ?? entry.Actor;
        context.Add(new IamAuditRecordEntity
        {
            Id = Guid.NewGuid(),
            OperationId = entry.OperationId,
            ParentOperationId = entry.ParentOperationId,
            Operation = Check.NullOrEmpty(record.Operation),
            Outcome = record.Outcome,
            ActorKind = actor?.Kind,
            ActorId = actor?.Id,
            Affected = record.Affected,
            ReasonCode = record.ReasonCode,
            Details = IamAuditRedaction.Serialize(record.Details),
            MessageId = entry.MessageId,
            CorrelationId = entry.CorrelationId,
            CausationId = entry.CausationId,
            ApplicationContext = entry.ApplicationContext,
            StartedAt = entry.StartedAt,
            RecordedAt = _time.GetUtcNow()
        });
    }
}

/// <summary>
/// Failure-path writer: a new DI scope, a fresh <see cref="IamDbContext"/> and its own audit-only coordinator transaction.
/// Never recurses, never touches the failed operation's context, bounded by <see cref="IamOptions.FailureAuditTimeout"/>.
/// </summary>
internal sealed class IamFailureAuditWriter(
    IServiceScopeFactory scopeFactory,
    IOptions<IamOptions> options,
    TimeProvider timeProvider,
    IamAuditHealth health,
    ILoggerFactory? loggerFactory = null) : IIamFailureAuditWriter
{
    private readonly IServiceScopeFactory _scopeFactory = Check.Null(scopeFactory);
    private readonly IOptions<IamOptions> _options = Check.Null(options);
    private readonly TimeProvider _time = Check.Null(timeProvider);
    private readonly IamAuditHealth _health = Check.Null(health);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<IamFailureAuditWriter>() ?? NullLogger.Instance;

    public async Task<Either<Exception, Unit>> RecordAsync(IamFailureAuditEntry entry)
    {
        Check.Null(entry);

        // The observer runs after the root completed: no execution scope is current, so this write is never attributed, checked or
        // classified as an IAM operation (no recursion).
        Either<Exception, Unit> result;
        try
        {
            if (entry.Outcome == IamAuditOutcome.Succeeded)
                throw new ArgumentException("The failure audit writer records only Denied, Failed and OutcomeUnknown outcomes.", nameof(entry));

            using var timeout = new CancellationTokenSource(_options.Value.FailureAuditTimeout);
            await using var scope = _scopeFactory.CreateAsyncScope();

            // RequiresNew: a fresh audit-only transaction even when called inside a running flow; never retried.
            var policy = new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: IamPersistence.StoreKey, RetryMode: TransactionRetryMode.Disabled);
            result = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(
                policy,
                async (services, token) =>
                {
                    var context = services.GetRequiredService<IamDbContext>();
                    context.Mode = IamTransactionMode.AuditOnly;
                    if (entry.Outcome == IamAuditOutcome.OutcomeUnknown)
                    {
                        var committed = await context.Set<IamAuditRecordEntity>().AsNoTracking()
                            .AnyAsync(a => a.OperationId == entry.OperationId && a.Outcome == IamAuditOutcome.Succeeded, token);
                        if (committed)
                            return Unit.Default;
                    }

                    context.Add(ToEntity(entry));
                    await context.SaveChangesAsync(token);
                    return Either<Exception, Unit>.Right(Unit.Default);
                },
                timeout.Token);
        }
        catch (Exception exception)
        {
            result = exception;
        }

        result.Match(
            Right: _ => _health.RecordSuccess(),
            Left: error =>
            {
                IamAuditTelemetry.FailureWriteErrors.Add(1, new KeyValuePair<string, object?>("operation", entry.Operation));
                _health.RecordFailure(_time.GetUtcNow(), entry, error);
                _logger.LogError(
                    error,
                    "IAM failure audit write failed for operation {Operation} ({OperationId}), outcome {Outcome}, subject {Subject}, correlation {CorrelationId}.",
                    entry.Operation, entry.OperationId, entry.Outcome, entry.Affected ?? entry.Actor?.ToString(), entry.CorrelationId);
            });

        return result;
    }

    private IamAuditRecordEntity ToEntity(IamFailureAuditEntry entry) => new()
    {
        Id = Guid.NewGuid(),
        OperationId = entry.OperationId,
        ParentOperationId = entry.ParentOperationId,
        Operation = entry.Operation,
        Outcome = entry.Outcome,
        ActorKind = entry.Actor?.Kind,
        ActorId = entry.Actor?.Id,
        Affected = entry.Affected,
        ReasonCode = entry.ReasonCode,
        Details = IamAuditRedaction.Serialize(entry.Details),
        MessageId = entry.MessageId,
        CorrelationId = entry.CorrelationId,
        CausationId = entry.CausationId,
        ApplicationContext = entry.ApplicationContext,
        StartedAt = entry.StartedAt,
        RecordedAt = entry.CompletedAt
    };
}

/// <summary>Audit details never carry credential material: values under credential-like keys are replaced.</summary>
internal static class IamAuditRedaction
{
    public const string Redacted = "[redacted]";

    private static readonly string[] SensitiveFragments =
        ["password", "secret", "token", "key", "recovery", "code", "credential", "hash", "otp", "pin", "cookie", "certificate"];

    public static string? Serialize(IReadOnlyDictionary<string, string>? details)
    {
        if (details is null || details.Count == 0)
            return null;

        var redacted = details.ToDictionary(
            pair => pair.Key,
            pair => IsSensitive(pair.Key) ? Redacted : pair.Value,
            StringComparer.Ordinal);
        return JsonSerializer.Serialize(redacted);
    }

    public static bool IsSensitive(string key)
        => SensitiveFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));
}

internal static class IamAuditTelemetry
{
    public const string MeterName = "NEvo.Iam";
    public const string FailureWriteErrorsName = "nevo.iam.audit.failure_write_errors";

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> FailureWriteErrors = Meter.CreateCounter<long>(
        FailureWriteErrorsName, unit: "{error}", description: "IAM failure audit records that could not be written.");
}

/// <summary>
/// State behind the <c>nevo-iam-audit</c> health check: <c>Degraded</c> after a failure-audit write error until a later
/// failure-audit write succeeds.
/// </summary>
internal sealed class IamAuditHealth
{
    private readonly object _gate = new();
    private long _errors;
    private DateTimeOffset? _lastFailureAt;
    private string? _lastFailure;
    private bool _degraded;

    public void RecordSuccess()
    {
        lock (_gate) { _degraded = false; }
    }

    public void RecordFailure(DateTimeOffset at, IamFailureAuditEntry entry, Exception error)
    {
        lock (_gate)
        {
            _errors++;
            _degraded = true;
            _lastFailureAt = at;
            _lastFailure = $"{entry.Operation} ({entry.OperationId}): {error.GetType().Name}";
        }
    }

    public HealthCheckResult Check()
    {
        lock (_gate)
        {
            var data = new Dictionary<string, object> { ["failure_write_errors"] = _errors };
            if (_lastFailureAt is { } at)
                data["last_failure_at"] = at;
            if (_lastFailure is { } last)
                data["last_failure"] = last;

            return _degraded
                ? HealthCheckResult.Degraded("The latest IAM failure audit write failed; a failure record may be missing.", data: data)
                : HealthCheckResult.Healthy("IAM failure audit writes succeed.", data);
        }
    }
}

internal sealed class IamAuditHealthCheck(IamAuditHealth health) : IHealthCheck
{
    public const string Name = "nevo-iam-audit";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(health.Check());
}

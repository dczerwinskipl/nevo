using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Audit.Extensibility;
using NEvo.Core;

namespace NEvo.Audit.Internal;

/// <summary>
/// Failure-path writer: a new DI scope and the log's store adapter resolved from it, bounded by
/// <see cref="AuditOptions.FailureWriteTimeout"/>. The observer runs after the root completed, so no execution scope is current
/// and the write is never itself an audited operation (no recursion). Errors are logged, counted and reported by the health
/// check; they never reach the caller.
/// </summary>
internal sealed class AuditFailureWriter(
    IServiceScopeFactory scopeFactory,
    IOptions<AuditOptions> options,
    TimeProvider timeProvider,
    AuditHealth health,
    ILoggerFactory? loggerFactory = null)
{
    private readonly IServiceScopeFactory _scopeFactory = Check.Null(scopeFactory);
    private readonly IOptions<AuditOptions> _options = Check.Null(options);
    private readonly TimeProvider _time = Check.Null(timeProvider);
    private readonly AuditHealth _health = Check.Null(health);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<AuditFailureWriter>() ?? NullLogger.Instance;

    public async Task<Either<Exception, Unit>> RecordAsync(string storeKey, AuditFailure failure)
    {
        Either<Exception, Unit> result;
        try
        {
            if (failure.Outcome == AuditOutcome.Succeeded)
            {
                throw new ArgumentException("The failure writer records only Denied, Failed and OutcomeUnknown outcomes.", nameof(failure));
            }

            using var timeout = new CancellationTokenSource(_options.Value.FailureWriteTimeout);
            await using var scope = _scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetServices<IAuditStore>()
                .FirstOrDefault(s => string.Equals(AuditStores.Normalize(s.StoreKey), storeKey, StringComparison.Ordinal))
                ?? throw new AuditConfigurationException($"Store '{AuditRuntime.DisplayKey(storeKey)}' has no audit log.");
            result = await store.WriteFailureAsync(failure with { Details = AuditRedaction.Apply(failure.Details) }, timeout.Token);
        }
        catch (Exception exception)
        {
            result = exception;
        }

        result.Match(
            Right: _ => _health.RecordSuccess(storeKey),
            Left: error =>
            {
                AuditTelemetry.FailureWriteErrors.Add(1, new KeyValuePair<string, object?>("store", AuditRuntime.DisplayKey(storeKey)));
                _health.RecordFailure(storeKey, _time.GetUtcNow(), failure, error);
                _logger.LogError(
                    error,
                    "Audit failure write failed for operation {Operation} ({OperationId}) on store {Store}, outcome {Outcome}, correlation {CorrelationId}.",
                    failure.Operation, failure.OperationId, AuditRuntime.DisplayKey(storeKey), failure.Outcome, failure.Metadata.CorrelationId);
            });

        return result;
    }
}

internal static class AuditTelemetry
{
    public const string MeterName = "NEvo.Audit";
    public const string FailureWriteErrorsName = "nevo.audit.failure_write_errors";

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> FailureWriteErrors = Meter.CreateCounter<long>(
        FailureWriteErrorsName, unit: "{error}", description: "Audit failure records that could not be written.");
}

/// <summary>State behind the <c>nevo-audit</c> health check: a store is degraded after a failure-write error until a later failure write on it succeeds.</summary>
internal sealed class AuditHealth
{
    private readonly object _gate = new();
    private readonly Dictionary<string, StoreState> _stores = [];

    private sealed class StoreState
    {
        public long Errors;
        public bool Degraded;
        public DateTimeOffset? LastFailureAt;
        public string? LastFailure;
    }

    public void RecordSuccess(string storeKey)
    {
        lock (_gate)
        {
            if (_stores.TryGetValue(storeKey, out var state))
            {
                state.Degraded = false;
            }
        }
    }

    public void RecordFailure(string storeKey, DateTimeOffset at, AuditFailure failure, Exception error)
    {
        lock (_gate)
        {
            if (!_stores.TryGetValue(storeKey, out var state))
            {
                _stores[storeKey] = state = new StoreState();
            }

            state.Errors++;
            state.Degraded = true;
            state.LastFailureAt = at;
            state.LastFailure = $"{failure.Operation} ({failure.OperationId}): {error.GetType().Name}";
        }
    }

    public HealthCheckResult Check()
    {
        lock (_gate)
        {
            var data = new Dictionary<string, object>();
            foreach (var (key, state) in _stores)
            {
                var name = AuditRuntime.DisplayKey(key);
                data[$"{name}.failure_write_errors"] = state.Errors;
                if (state.LastFailureAt is { } at)
                {
                    data[$"{name}.last_failure_at"] = at;
                }

                if (state.LastFailure is { } last)
                {
                    data[$"{name}.last_failure"] = last;
                }
            }

            var degraded = _stores.Where(s => s.Value.Degraded).Select(s => AuditRuntime.DisplayKey(s.Key)).ToArray();
            return degraded.Length > 0
                ? HealthCheckResult.Degraded($"The latest audit failure write failed on store(s) {string.Join(", ", degraded)}; a failure record may be missing.", data: data)
                : HealthCheckResult.Healthy("Audit failure writes succeed.", data);
        }
    }
}

/// <summary>
/// The <c>nevo-audit</c> health check: <c>Degraded</c> per store after a failure-record write error until a later failure write on
/// that store succeeds. Register it with <c>AddHealthChecks().AddCheck&lt;NevoAuditHealthCheck&gt;(NevoAuditHealthCheck.Name)</c>.
/// </summary>
public sealed class NevoAuditHealthCheck : IHealthCheck
{
    public const string Name = "nevo-audit";

    private readonly AuditHealth _health;

    /// <summary>Created by the host's health-check registration (dependency injection); needs <c>AddNevoAudit</c>.</summary>
    public NevoAuditHealthCheck(IServiceProvider services) => _health = services.GetService(typeof(AuditHealth)) as AuditHealth
        ?? throw new InvalidOperationException("NEvo.Audit is not registered; call AddNevoAudit before adding the nevo-audit health check.");

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(_health.Check());
}

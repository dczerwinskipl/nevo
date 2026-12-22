using NEvo.Core;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

/// <summary>
/// Thread-safe holder of ONE frame's snapshot (DEC-09: lazy, refresh on expiry, fail closed).
/// Resolves only when called, shares one in-flight resolution between concurrent callers, never memoizes
/// failures or cancellation and never hands out an expired snapshot.
/// </summary>
public sealed class AccessSnapshotMemo
{
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private AccessSnapshot? _current;
    private Flight? _flight;

    public AccessSnapshotMemo() : this(TimeProvider.System)
    {
    }

    public AccessSnapshotMemo(TimeProvider timeProvider) => _time = Check.Null(timeProvider);

    /// <summary>For diagnostics only; authorization always goes through <see cref="GetOrResolveAsync"/>.</summary>
    public Option<AccessSnapshot> Current
    {
        get
        {
            lock (_gate)
                return _current is null ? Option<AccessSnapshot>.None : Option<AccessSnapshot>.Some(_current);
        }
    }

    public async Task<Either<Exception, AccessSnapshot>> GetOrResolveAsync(
        Func<CancellationToken, Task<Either<Exception, AccessSnapshot>>> resolve,
        TimeSpan maxAge,
        CancellationToken cancellationToken)
    {
        Check.Null(resolve);

        if (cancellationToken.IsCancellationRequested)
            return new OperationCanceledException(cancellationToken);

        Flight flight;
        lock (_gate)
        {
            if (_current is { } snapshot)
            {
                if (_time.GetUtcNow() - snapshot.ResolvedAt <= maxAge)
                    return snapshot;

                // Expired: never used again, even when the refresh fails.
                _current = null;
            }

            flight = _flight ??= StartFlight(resolve);
            flight.Waiters++;
        }

        try
        {
            return await flight.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new OperationCanceledException(cancellationToken);
        }
        finally
        {
            var abandon = false;
            lock (_gate)
            {
                if (--flight.Waiters == 0 && !flight.Task.IsCompleted)
                {
                    // Nobody is waiting any more: abandon the resolution and never share it with later callers.
                    if (ReferenceEquals(_flight, flight))
                        _flight = null;
                    abandon = true;
                }
            }

            if (abandon)
            {
                // Signalled outside the lock: provider callbacks run synchronously and must neither block the memo nor replace the caller's result.
                try
                {
                    flight.Cts.Cancel();
                }
                catch
                {
                    // A throwing cancellation callback never changes the outcome of this call.
                }
            }
        }
    }

    private Flight StartFlight(Func<CancellationToken, Task<Either<Exception, AccessSnapshot>>> resolve)
    {
        var flight = new Flight();
        flight.Task = Task.Run(() => RunAsync(flight, resolve));
        return flight;
    }

    private async Task<Either<Exception, AccessSnapshot>> RunAsync(
        Flight flight,
        Func<CancellationToken, Task<Either<Exception, AccessSnapshot>>> resolve)
    {
        Either<Exception, AccessSnapshot> result;
        try
        {
            result = await resolve(flight.Cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = ex;
        }

        result.TryGetLeft(out _, out var snapshot);
        lock (_gate)
        {
            // Only the flight that still owns the memo may publish: an abandoned (detached) flight never does,
            // even when it completes before its cancellation is signalled or ignores cancellation.
            var owned = ReferenceEquals(_flight, flight);
            if (owned)
                _flight = null;
            if (owned && result.IsRight && snapshot is not null)
                _current = snapshot;
        }

        return result;
    }

    private sealed class Flight
    {
        public CancellationTokenSource Cts { get; } = new();

        public Task<Either<Exception, AccessSnapshot>> Task { get; set; } = null!;

        public int Waiters { get; set; }
    }
}

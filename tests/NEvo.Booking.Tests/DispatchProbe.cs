using System.Collections.Concurrent;
using System.Diagnostics;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Booking.Availability.Contracts;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Tests;

/// <summary>
/// Stands between a module and the commands it sends, in either setup: it makes the sender fail after the receiver has done its
/// work, and records how long each command took. A crash is that failure with the cleanup of the sender skipped on purpose.
/// </summary>
public sealed class DispatchProbe
{
    private readonly ConcurrentQueue<(Type Command, TimeSpan Took)> _sent = new();
    private readonly ConcurrentDictionary<Type, int> _started = new();

    /// <summary>The sender of this command fails after it was handled with success, so its change is not committed.</summary>
    public Type? FailAfter { get; set; }

    /// <summary><see cref="ReleaseHold"/> is not sent: what a sender that has crashed does not do.</summary>
    public bool SkipRelease { get; set; }

    /// <summary>How often a command was sent. A repetition of the HTTP client is not counted.</summary>
    public int Count<TCommand>() => _started.GetValueOrDefault(typeof(TCommand));

    public IReadOnlyList<TimeSpan> Durations<TCommand>() => [.. _sent.Where(s => s.Command == typeof(TCommand)).Select(s => s.Took)];

    public void Use(IServiceCollection services)
    {
        var dispatcher = services.Single(d => d.ServiceType == typeof(ICommandDispatcher)).ImplementationType!;
        services.Replace(ServiceDescriptor.Scoped<ICommandDispatcher>(provider =>
            new Probed((ICommandDispatcher)ActivatorUtilities.CreateInstance(provider, dispatcher), this)));
    }

    private sealed class Probed(ICommandDispatcher inner, DispatchProbe probe) : ICommandDispatcher
    {
        public async Task<Either<Exception, Unit>> DispatchAsync(Command command, CancellationToken cancellationToken)
        {
            if (command is ReleaseHold && probe.SkipRelease)
            {
                return unit;
            }

            probe._started.AddOrUpdate(command.GetType(), 1, (_, count) => count + 1);
            var watch = Stopwatch.StartNew();
            var result = await inner.DispatchAsync(command, cancellationToken);
            probe._sent.Enqueue((command.GetType(), watch.Elapsed));

            return result.IsRight && probe.FailAfter == command.GetType()
                ? new InvalidOperationException($"The test fails the sender of {command.GetType().Name} after it was handled.")
                : result;
        }

        public async Task<Either<Exception, TResult>> DispatchAsync<TResult>(Command<TResult> command, CancellationToken cancellationToken)
        {
            probe._started.AddOrUpdate(command.GetType(), 1, (_, count) => count + 1);
            var watch = Stopwatch.StartNew();
            var result = await inner.DispatchAsync(command, cancellationToken);
            probe._sent.Enqueue((command.GetType(), watch.Elapsed));

            return result.IsRight && probe.FailAfter == command.GetType()
                ? new InvalidOperationException($"The test fails the sender of {command.GetType().Name} after it was handled.")
                : result;
        }
    }
}

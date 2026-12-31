using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Web.Tests;

/// <summary>Whether /dispatch says that an event may be sent again, with the real mapper, pipeline and handlers.</summary>
public sealed class DispatchEventOutcomeTests
{
    public enum Failure
    {
        None, TimeLimit, TransientDb, PermanentDb, KnownToProvider, Refused, NotFound, Forbidden, Thrown, ThrownTimeLimit,
        UnreachableAfterConnectionError, UnreachableAfterCancellation, Cancellation, UncertainCommit, CancelledTimeLimit
    }

    public record SingleEvent(Failure Failure) : Event;
    public record SequentialEvent(Failure First, Failure Second) : Event;
    [EventExecution(EventExecutionMode.Parallel)]
    public record ParallelEvent(Failure First, Failure Second) : Event;
    public record IsolatedEvent(Failure Failure) : Event;
    public record WrappedEvent(Failure First, Failure Second) : Event;

    private sealed class WrapperException(Exception inner) : Exception("wrapped", inner);

    private sealed class ProviderTransientException : Exception;

    private sealed class FakeDbException(bool isTransient) : DbException("database")
    {
        public override bool IsTransient => isTransient;
    }

    private static Task<Either<Exception, Unit>> Run(Failure failure)
    {
        if (failure == Failure.Thrown) throw new InvalidOperationException("thrown");
        if (failure == Failure.ThrownTimeLimit) throw new TimeoutException("thrown");

        Either<Exception, Unit> result = failure switch
        {
            Failure.None => Unit.Default,
            Failure.TimeLimit => new TimeoutException(),
            Failure.TransientDb => new FakeDbException(isTransient: true),
            Failure.PermanentDb => new FakeDbException(isTransient: false),
            Failure.KnownToProvider => new ProviderTransientException(),
            Failure.Refused => new MessageRefusedException("room.not-available", "taken"),
            Failure.NotFound => new ResourceNotFoundException("gone"),
            Failure.Forbidden => new UnauthorizedAccessException("no"),
            Failure.UnreachableAfterConnectionError => new MessageReceiverUnavailableException("rooms", false, new HttpRequestException()),
            Failure.UnreachableAfterCancellation => new MessageReceiverUnavailableException("rooms", true, new TaskCanceledException()),
            Failure.Cancellation => new OperationCanceledException(),
            Failure.UncertainCommit => new TransactionCommitOutcomeUncertainException(Guid.NewGuid(), "unknown", new TimeoutException()),
            Failure.CancelledTimeLimit => new TimeoutException("time limit", new TaskCanceledException()),
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        return Task.FromResult(result);
    }

    public class SingleHandler : IEventHandler<SingleEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SingleEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.Failure);
    }

    public class SequentialFirstHandler : IEventHandler<SequentialEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SequentialEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.First);
    }

    public class SequentialSecondHandler : IEventHandler<SequentialEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SequentialEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.Second);
    }

    public class ParallelFirstHandler : IEventHandler<ParallelEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(ParallelEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.First);
    }

    public class ParallelSecondHandler : IEventHandler<ParallelEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(ParallelEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.Second);
    }

    [Transactional(TransactionPropagation.RequiresNew)]
    public class IsolatedHandler : IEventHandler<IsolatedEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(IsolatedEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Run(message.Failure);
    }

    // As a handler that returns the Left of a nested publish inside an exception of its own.
    public class WrappedHandler : IEventHandler<WrappedEvent>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(WrappedEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            var errors = new List<Exception>();
            foreach (var failure in new[] { message.First, message.Second })
            {
                (await Run(failure)).IfLeft(errors.Add);
            }

            return new WrapperException(new AggregateException(errors));
        }
    }

    public static TheoryData<IMessage, string> WithAndWithoutProvider => new()
    {
        { new SingleEvent(Failure.TimeLimit), "unavailable" },
        { new SingleEvent(Failure.ThrownTimeLimit), "unavailable" },
        { new SingleEvent(Failure.TransientDb), "unavailable" },
        { new SingleEvent(Failure.UnreachableAfterConnectionError), "unavailable" },
        { new SingleEvent(Failure.UnreachableAfterCancellation), "unavailable" },
        { new SingleEvent(Failure.PermanentDb), "failed" },
        { new SingleEvent(Failure.Refused), "failed" },
        { new SingleEvent(Failure.NotFound), "failed" },
        { new SingleEvent(Failure.Forbidden), "failed" },
        { new SingleEvent(Failure.Thrown), "failed" },
        { new SingleEvent(Failure.Cancellation), "failed" },
        { new SingleEvent(Failure.UncertainCommit), "failed" },
        { new SingleEvent(Failure.CancelledTimeLimit), "failed" },
        { new SequentialEvent(Failure.TimeLimit, Failure.TimeLimit), "unavailable" },
        { new SequentialEvent(Failure.Refused, Failure.None), "failed" },
        { new ParallelEvent(Failure.TimeLimit, Failure.TimeLimit), "unavailable" },
        { new ParallelEvent(Failure.TimeLimit, Failure.Refused), "failed" },
        { new ParallelEvent(Failure.Refused, Failure.TimeLimit), "failed" },
        { new WrappedEvent(Failure.TimeLimit, Failure.TimeLimit), "unavailable" },
        { new WrappedEvent(Failure.TimeLimit, Failure.Refused), "failed" },
        { new WrappedEvent(Failure.Refused, Failure.TimeLimit), "failed" },
        { new WrappedEvent(Failure.TimeLimit, Failure.Cancellation), "failed" },
        { new WrappedEvent(Failure.Cancellation, Failure.TimeLimit), "failed" },
    };

    [Theory]
    [MemberData(nameof(WithAndWithoutProvider))]
    public async Task Event_WithoutProvider(IMessage message, string outcome)
        => await AssertOutcome(message, withProvider: false, outcome);

    [Theory]
    [MemberData(nameof(WithAndWithoutProvider))]
    public async Task Event_WithProvider(IMessage message, string outcome)
        => await AssertOutcome(message, withProvider: true, outcome);

    [Theory]
    [InlineData(false, "failed")]
    [InlineData(true, "unavailable")]
    public async Task Event_TransientOnlyByTheProvider(bool withProvider, string outcome)
    {
        await AssertOutcome(new SingleEvent(Failure.KnownToProvider), withProvider, outcome);
        await AssertOutcome(new WrappedEvent(Failure.KnownToProvider, Failure.KnownToProvider), withProvider, outcome);
    }

    // The pipeline has no transactions here, so only the endpoint asks for the provider.
    [Theory]
    [InlineData(Failure.Refused, "failed", "taken")]
    [InlineData(Failure.TimeLimit, "unavailable", "timed out")]
    public async Task ProviderThatCannotBeBuilt_DoesNotHideTheError(Failure failure, string outcome, string detail)
    {
        var problem = await AssertOutcome(new SingleEvent(failure), withProvider: false, outcome,
            services => services.AddScoped<ITransactionProvider>(_ => throw new InvalidOperationException("no provider")));

        problem.GetProperty("detail").GetString().Should().Contain(detail);
    }

    // Without a transaction both handlers run, so the second error counts too.
    [Fact]
    public async Task SequentialEvent_WithoutProvider_SeesEveryError()
        => await AssertOutcome(new SequentialEvent(Failure.TimeLimit, Failure.Refused), withProvider: false, "failed");

    // An isolated handler needs a transaction provider.
    [Theory]
    [InlineData(Failure.TimeLimit, "unavailable")]
    [InlineData(Failure.Refused, "failed")]
    public async Task IsolatedHandlerFailure_IsReadFromItsCause(Failure failure, string outcome)
        => await AssertOutcome(new IsolatedEvent(failure), withProvider: true, outcome);

    private static async Task<JsonElement> AssertOutcome(IMessage message, bool withProvider, string outcome,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddEvents();
        if (withProvider)
        {
            builder.Services.AddTransactionalMessaging();
            builder.Services.AddScoped<ITransactionProvider, FakeTransactionProvider>();
        }

        configure?.Invoke(builder.Services);
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(SingleHandler));
            o.Handlers.Add(typeof(SequentialFirstHandler));
            o.Handlers.Add(typeof(SequentialSecondHandler));
            o.Handlers.Add(typeof(ParallelFirstHandler));
            o.Handlers.Add(typeof(ParallelSecondHandler));
            o.Handlers.Add(typeof(WrappedHandler));
            if (withProvider) o.Handlers.Add(typeof(IsolatedHandler));
        });
        await using var app = builder.Build();
        app.MapMessagesEndpoints();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var envelope = app.Services.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(Right: dto => dto, Left: ex => throw ex);

        var response = await http.PostAsJsonAsync("/internal/messages/dispatch", envelope);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("nevoOutcome").GetString().Should().Be(outcome, problem.GetProperty("detail").GetString());
        problem.TryGetProperty("nevoCode", out _).Should().BeFalse();
        return problem;
    }

    private sealed class FakeTransactionProvider : ITransactionProvider
    {
        public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
            TransactionOptions options,
            Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
            CancellationToken cancellationToken = default)
            => await action(new FakeBoundary(), cancellationToken);

        public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState)
        {
            // Reads the causes through InnerException, as the EF provider does.
            for (var cause = exception; cause is not null; cause = cause.InnerException!)
            {
                if (cause is ProviderTransientException or TimeoutException)
                {
                    return completionState == TransactionCompletionState.RolledBack;
                }
            }

            return false;
        }
    }

    private sealed class FakeBoundary : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey => null;
        public System.Data.IsolationLevel? IsolationLevel => null;
        public bool IsRollbackOnly { get; private set; }
        public Exception? RollbackReason { get; private set; }
        public TransactionCompletionState State => TransactionCompletionState.Active;

        public void MarkRollbackOnly(Exception? reason = null)
        {
            IsRollbackOnly = true;
            RollbackReason ??= reason;
        }

        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }
}

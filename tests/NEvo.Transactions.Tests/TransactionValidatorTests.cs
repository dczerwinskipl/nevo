using System.Data;
using Microsoft.Extensions.Logging;
using NEvo.Transactions.Engine;
using static NEvo.Transactions.Tests.WorkExtensions;

namespace NEvo.Transactions.Tests;

public sealed class TransactionValidatorTests
{
    private readonly List<string> _calls = [];
    private readonly ServiceCollection _services = new();

    private ServiceProvider Start()
    {
        _services.AddSingleton<ITransactionProvider>(new Provider(_calls, _commitError));
        _services.AddTransactionalExecution(options => options.Retry.BaseDelay = TimeSpan.Zero);
        return _services.BuildServiceProvider(validateScopes: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_WithoutValidators_PreservesProviderCheckpointAndCompletionCounts(bool succeeds)
    {
        // Arrange
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();
        Outcome outcome = succeeds ? Ok : new Exception();

        // Act
        var result = await scope.ServiceProvider.Executor().ExecuteAsync(_ => Task.FromResult(outcome));

        // Assert
        result.IsRight.Should().Be(succeeds);
        _calls.Should().Equal(succeeds ? new[] { "checkpoint", "commit" } : new[] { "rollback" });
    }

    private Exception? _commitError;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_SingleValidator_CheckpointsBeforeValidationAndHonorsResult(bool fails)
    {
        // Arrange
        var error = new Exception();
        Register("one", _ => fails ? error : Ok);
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.Executor().ExecuteAsync(_ => Task.FromResult(Ok));

        // Assert
        if (fails)
        {
            result.Should().BeLeft().Which.Should().BeSameAs(error);
            _calls.Should().Equal("checkpoint", "one", "abandon one", "rollback");
        }
        else
        {
            result.Should().BeRight();
            _calls.Should().Equal("checkpoint", "one", "checkpoint", "commit");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ValidatorFails_StopsInOrderAndAbandonsEveryoneDespiteCleanupError(bool throws)
    {
        // Arrange
        var error = new Exception();
        var cleanupError = new Exception();
        var logger = new RecordingLogger();
        _services.AddSingleton<ILogger<TransactionEngine>>(logger);
        Register("first", _ => Ok, () => throw cleanupError);
        Register("second", _ => throws ? throw error : error);
        Register("third", _ => Ok);
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.Executor().ExecuteAsync(_ => Task.FromResult(Ok));

        // Assert
        result.Should().BeLeft().Which.Should().BeSameAs(error);
        logger.Errors.Should().Equal(cleanupError);
        _calls.Should().Equal("checkpoint", "first", "second", "abandon first", "abandon second", "abandon third", "rollback");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_OperationFails_ClearsScopedStateBeforeNextTransaction(bool throws)
    {
        // Arrange
        var error = new Exception();
        var pending = true;
        Register("one", _ => pending ? error : Ok, () => pending = false);
        Register("two", _ => Ok);
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();
        var executor = scope.ServiceProvider.Executor();

        // Act
        var failed = await executor.ExecuteAsync<Unit>(_ => throws ? throw error : Task.FromResult<Outcome>(error));
        var next = await executor.ExecuteAsync(_ => Task.FromResult(Ok));

        // Assert
        failed.Should().BeLeft().Which.Should().BeSameAs(error);
        next.Should().BeRight();
        _calls.Should().Equal("abandon one", "abandon two", "rollback", "checkpoint", "one", "two", "checkpoint", "commit");
    }

    [Fact]
    public async Task ExecuteAsync_CommitFails_DoesNotAbandon()
    {
        // Arrange
        _commitError = new Exception();
        Register("one", _ => Ok);
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.Executor().ExecuteAsync(_ => Task.FromResult(Ok));

        // Assert
        result.Should().BeLeft().Which.Should().BeSameAs(_commitError);
        _calls.Should().Equal("checkpoint", "one", "checkpoint", "commit");
    }

    [Fact]
    public async Task ExecuteAsync_IgnoredJoinedFailure_AbandonsRollbackOnlyTransaction()
    {
        // Arrange
        Register("one", _ => Ok);
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();
        var executor = scope.ServiceProvider.Executor();

        // Act
        var result = await executor.ExecuteAsync<Unit>(async _ =>
        {
            await executor.ExecuteAsync(_ => Task.FromResult<Outcome>(new Exception()));
            return Ok;
        });

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        _calls.Should().Equal("abandon one", "rollback");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_NestedWork_ValidatesOnlyInEachOpeningScope(bool requiresNew)
    {
        // Arrange
        Register("validate", _ => Ok);
        var policy = requiresNew ? TransactionPolicy.RequiresNew : TransactionPolicy.Required;
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();
        var executor = scope.ServiceProvider.Executor();

        // Act
        var result = await executor.ExecuteAsync<Unit>(async _ =>
        {
            var inner = await executor.ExecuteAsync<IServiceProvider, Unit>(policy, (_, _) => Task.FromResult(Ok));
            _calls.Add("outer resumes");
            return inner;
        });

        // Assert
        result.Should().BeRight();
        string[] completion = ["checkpoint", "validate", "checkpoint", "commit"];
        string[] expected = requiresNew ? [.. completion, "outer resumes", .. completion] : ["outer resumes", .. completion];
        _calls.Should().Equal(expected);
    }

    [Fact]
    public async Task ExecuteAsync_TransientValidationFailure_RetriesInFreshScope()
    {
        // Arrange
        var scopes = new List<IServiceProvider>();
        Register("validate", services =>
        {
            scopes.Add(services);
            return scopes.Count == 1 ? new TimeoutException() : Ok;
        });
        await using var root = Start();
        await using var scope = root.CreateAsyncScope();
        var policy = new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled);

        // Act
        var result = await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(
            policy, (_, _) => Task.FromResult(Ok));

        // Assert
        result.Should().BeRight();
        scopes.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        _calls.Should().Equal("checkpoint", "validate", "abandon validate", "rollback", "checkpoint", "validate", "checkpoint", "commit");
    }

    private void Register(string name, Func<IServiceProvider, Outcome> validate, Action? abandon = null)
        => _services.AddScoped<ITransactionValidator>(services => new Validator(services, _calls, name, validate, abandon));

    private sealed class Validator(IServiceProvider services, List<string> calls, string name,
        Func<IServiceProvider, Outcome> validate, Action? abandon) : ITransactionValidator
    {
        public Task<Outcome> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
        {
            services.Transaction().Should().BeSameAs(transaction);
            calls.Add(name);
            return Task.FromResult(validate(services));
        }

        public void Abandon(ITransactionBoundary transaction)
        {
            services.Transaction().Should().BeSameAs(transaction);
            calls.Add("abandon " + name);
            abandon?.Invoke();
        }
    }

    private sealed class RecordingLogger : ILogger<TransactionEngine>
    {
        public List<Exception?> Errors { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Errors.Add(exception);
    }

    private sealed class Provider(List<string> calls, Exception? commitError) : ITransactionProvider
    {
        public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState) => false;

        public async Task<Either<Exception, T>> ExecuteInTransactionAsync<T>(TransactionOptions options,
            Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, T>>> action,
            CancellationToken cancellationToken = default)
        {
            var boundary = new Boundary(calls);
            var result = await action(boundary, cancellationToken);
            if (result.IsLeft || boundary.IsRollbackOnly)
            {
                calls.Add("rollback");
                boundary.State = TransactionCompletionState.RolledBack;
                return result;
            }

            await boundary.CheckpointAsync(cancellationToken);
            calls.Add("commit");
            if (commitError is not null)
            {
                boundary.State = TransactionCompletionState.CommitOutcomeUncertain;
                return commitError;
            }

            boundary.State = TransactionCompletionState.Committed;
            return result;
        }
    }

    private sealed class Boundary(List<string> calls) : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey => null;
        public IsolationLevel? IsolationLevel => null;
        public bool IsRollbackOnly { get; private set; }
        public Exception? RollbackReason { get; private set; }
        public TransactionCompletionState State { get; set; }

        public void MarkRollbackOnly(Exception? reason = null)
        {
            IsRollbackOnly = true;
            RollbackReason ??= reason;
        }

        public Task<Outcome> CheckpointAsync(CancellationToken cancellationToken = default)
        {
            calls.Add("checkpoint");
            return Task.FromResult(Ok);
        }
    }
}

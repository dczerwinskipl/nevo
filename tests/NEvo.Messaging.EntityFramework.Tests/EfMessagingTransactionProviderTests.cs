using System.Data;
using System.Data.Common;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class EfTransactionProviderTests
{
    private static readonly Guid TxId = Guid.NewGuid();

    public static TheoryData<Exception, Type> EfFailures() => new()
    {
        { new EfTransactionGuaranteeException("guarantee"), typeof(TransactionGuaranteeException) },
        { new EfTransactionConfigurationException("config"), typeof(TransactionConfigurationException) },
        { new EfTransactionAbortedException(TxId, "aborted", new InvalidOperationException("reason")), typeof(TransactionAbortedException) },
        { new EfTransactionCommitOutcomeUncertainException(TxId, "uncertain", new TimeoutException()), typeof(TransactionCommitOutcomeUncertainException) },
        { new InvalidOperationException("business"), typeof(InvalidOperationException) }
    };

    [Theory]
    [MemberData(nameof(EfFailures))]
    public async Task ExecuteInTransaction_MapsEfExceptions_ToMessagingExceptions(Exception efFailure, Type expected)
    {
        var provider = new EfTransactionProvider(new FakeCoordinator { Failure = efFailure });

        var error = (await provider.ExecuteInTransactionAsync(new TransactionOptions(), (_, _) => Right(1))).ExpectLeft();

        error.Should().BeOfType(expected);
        error.Message.Should().Be(efFailure.Message);
    }

    [Fact]
    public async Task ExecuteInTransaction_PreservesTransactionIdAndInnerExceptions()
    {
        var reason = new InvalidOperationException("reason");
        var commitError = new TimeoutException("commit");
        var cleanup = new EfTransactionGuaranteeException("cleanup");

        var aborted = (await new EfTransactionProvider(new FakeCoordinator { Failure = new EfTransactionAbortedException(TxId, "aborted", reason) })
            .ExecuteInTransactionAsync(new TransactionOptions(), (_, _) => Right(1))).ExpectLeft();
        aborted.Should().BeOfType<TransactionAbortedException>().Which.TransactionId.Should().Be(TxId);
        aborted.InnerException.Should().BeSameAs(reason);

        var uncertain = (await new EfTransactionProvider(new FakeCoordinator { Failure = new EfTransactionCommitOutcomeUncertainException(TxId, "uncertain", commitError, cleanup) })
            .ExecuteInTransactionAsync(new TransactionOptions(), (_, _) => Right(1))).ExpectLeft();
        var mapped = uncertain.Should().BeOfType<TransactionCommitOutcomeUncertainException>().Subject;
        mapped.TransactionId.Should().Be(TxId);
        mapped.InnerException.Should().BeSameAs(commitError);
        mapped.CleanupException.Should().BeOfType<TransactionGuaranteeException>();
    }

    [Fact]
    public async Task ExecuteInTransaction_MapsInnerExceptionsOfAggregate_AndKeepsUntouchedAggregates()
    {
        var original = new InvalidOperationException("original");
        var mappedAggregate = (await new EfTransactionProvider(new FakeCoordinator { Failure = new AggregateException(original, new EfTransactionGuaranteeException("cleanup")) })
            .ExecuteInTransactionAsync(new TransactionOptions(), (_, _) => Right(1))).ExpectLeft();
        var aggregate = mappedAggregate.Should().BeOfType<AggregateException>().Subject;
        aggregate.InnerExceptions[0].Should().BeSameAs(original);
        aggregate.InnerExceptions[1].Should().BeOfType<TransactionGuaranteeException>();

        var untouched = new AggregateException(original);
        (await new EfTransactionProvider(new FakeCoordinator { Failure = untouched })
            .ExecuteInTransactionAsync(new TransactionOptions(), (_, _) => Right(1))).ExpectLeft().Should().BeSameAs(untouched);
    }

    [Fact]
    public async Task ExecuteInTransaction_PassesOptions_AndExposesTheEfTransactionAsBoundary()
    {
        var coordinator = new FakeCoordinator();
        var provider = new EfTransactionProvider(coordinator);
        ITransactionBoundary? seen = null;

        var result = await provider.ExecuteInTransactionAsync(
            new TransactionOptions(IsolationLevel.Serializable, "Orders", TransactionRetryMode.Enabled),
            (boundary, _) =>
            {
                seen = boundary;
                boundary.MarkRollbackOnly(new InvalidOperationException("doomed"));
                return Right(7);
            });

        result.ExpectRight().Should().Be(7);
        coordinator.ReceivedOptions.Should().Be(new EfTransactionOptions(IsolationLevel.Serializable, "Orders"));
        seen!.TransactionId.Should().Be(coordinator.Transaction.TransactionId);
        seen.StoreKey.Should().Be("Orders");
        seen.IsolationLevel.Should().Be(IsolationLevel.Serializable);
        seen.IsRollbackOnly.Should().BeTrue();
        seen.RollbackReason!.Message.Should().Be("doomed");
    }

    [Theory]
    [InlineData(EfTransactionCompletionState.Active, TransactionCompletionState.Active)]
    [InlineData(EfTransactionCompletionState.Committed, TransactionCompletionState.Committed)]
    [InlineData(EfTransactionCompletionState.RolledBack, TransactionCompletionState.RolledBack)]
    [InlineData(EfTransactionCompletionState.CommitOutcomeUncertain, TransactionCompletionState.CommitOutcomeUncertain)]
    public async Task Boundary_MapsCompletionState(EfTransactionCompletionState efState, TransactionCompletionState expected)
    {
        var coordinator = new FakeCoordinator();
        coordinator.Transaction.State = efState;
        TransactionCompletionState? seen = null;

        await new EfTransactionProvider(coordinator).ExecuteInTransactionAsync(new TransactionOptions(), (boundary, _) =>
        {
            seen = boundary.State;
            return Right(1);
        });

        seen.Should().Be(expected);
    }

    [Fact]
    public async Task Boundary_Checkpoint_MapsEfFailures()
    {
        var coordinator = new FakeCoordinator();
        coordinator.Transaction.CheckpointFailure = new EfTransactionGuaranteeException("not active");
        Either<Exception, Unit> checkpoint = Unit.Default;

        await new EfTransactionProvider(coordinator).ExecuteInTransactionAsync(new TransactionOptions(), async (boundary, ct) =>
        {
            checkpoint = await boundary.CheckpointAsync(ct);
            return Either<Exception, int>.Right(1);
        });

        checkpoint.ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task IsTransientFailure_ConcurrencyConflict_FollowsRetryOnConcurrencyConflict(bool retryOnConflict, bool expected)
    {
        await using var provider = BuildProvider(o => o.Retry.RetryOnConcurrencyConflict = retryOnConflict);
        await using var scope = provider.CreateAsyncScope();
        var transactions = scope.ServiceProvider.GetRequiredService<ITransactionProvider>();

        transactions.IsTransientFailure(new DbUpdateConcurrencyException("conflict"), TransactionCompletionState.RolledBack).Should().Be(expected);
        transactions.IsTransientFailure(new TransactionAbortedException(TxId, "aborted", new DbUpdateConcurrencyException("conflict")), TransactionCompletionState.RolledBack)
            .Should().Be(expected);
        transactions.IsTransientFailure(new DbUpdateConcurrencyException("conflict"), TransactionCompletionState.CommitOutcomeUncertain).Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task IsTransientFailure_TheGeneralConflict_FollowsRetryOnConcurrencyConflict_AndADerivedTypeNever(bool retryOnConflict, bool expected)
    {
        await using var provider = BuildProvider(o => o.Retry.RetryOnConcurrencyConflict = retryOnConflict);
        await using var scope = provider.CreateAsyncScope();
        var transactions = scope.ServiceProvider.GetRequiredService<ITransactionProvider>();
        var efConflict = new DbUpdateConcurrencyException("conflict");

        transactions.IsTransientFailure(new ConcurrencyConflictException(innerException: efConflict), TransactionCompletionState.RolledBack)
            .Should().Be(expected);
        transactions.IsTransientFailure(new DerivedConflict(efConflict), TransactionCompletionState.RolledBack).Should().BeFalse();
    }

    private sealed class DerivedConflict(Exception inner) : ConcurrencyConflictException("derived", inner);

    [Fact]
    public async Task IsTransientFailure_ConcurrencyConflict_IsNotRetryable_WithoutTransactionalMessagingOptions()
    {
        await using var provider = BuildProvider(configure: null);
        await using var scope = provider.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<ITransactionProvider>()
            .IsTransientFailure(new DbUpdateConcurrencyException("conflict"), TransactionCompletionState.RolledBack).Should().BeFalse();
    }

    [Fact]
    public async Task IsTransientFailure_ClassifiesProviderAndMessagingFailures()
    {
        await using var provider = BuildProvider(o => o.Retry.RetryOnConcurrencyConflict = true);
        await using var scope = provider.CreateAsyncScope();
        var transactions = scope.ServiceProvider.GetRequiredService<ITransactionProvider>();
        var transient = new TransientDbException();

        transactions.IsTransientFailure(transient, TransactionCompletionState.RolledBack).Should().BeTrue();
        transactions.IsTransientFailure(new DbUpdateException("save", transient), TransactionCompletionState.RolledBack).Should().BeTrue();
        transactions.IsTransientFailure(new TimeoutException(), TransactionCompletionState.RolledBack).Should().BeTrue();
        transactions.IsTransientFailure(transient, TransactionCompletionState.CommitOutcomeUncertain).Should().BeFalse();
        transactions.IsTransientFailure(transient, TransactionCompletionState.Committed).Should().BeFalse();

        transactions.IsTransientFailure(new InvalidOperationException("business"), TransactionCompletionState.RolledBack).Should().BeFalse();
        transactions.IsTransientFailure(new OperationCanceledException(), TransactionCompletionState.RolledBack).Should().BeFalse();
        transactions.IsTransientFailure(new TransactionGuaranteeException("g", transient), TransactionCompletionState.RolledBack).Should().BeFalse();
        transactions.IsTransientFailure(new TransactionConfigurationException("c", transient), TransactionCompletionState.RolledBack).Should().BeFalse();
        transactions.IsTransientFailure(new DuplicateMessageProcessingException(Guid.NewGuid(), null, "d", transient), TransactionCompletionState.RolledBack).Should().BeFalse();
        transactions.IsTransientFailure(new TransactionCommitOutcomeUncertainException(TxId, "u", transient), TransactionCompletionState.RolledBack).Should().BeFalse();
    }

    private static ServiceProvider BuildProvider(Action<TransactionalMessagingOptions>? configure)
    {
        var services = new ServiceCollection();
        services.AddDbContext<MessagingTestDbContext>(o => o.UseSqlite("Data Source=:memory:"));
        if (configure is not null)
        {
            services.AddTransactionalMessaging(configure);
        }

        services.AddEntityFrameworkMessageTransactions<MessagingTestDbContext>();
        return services.BuildServiceProvider();
    }

    private static Task<Either<Exception, int>> Right(int value) => Task.FromResult(Either<Exception, int>.Right(value));

    private sealed class TransientDbException() : DbException("transient")
    {
        public override bool IsTransient => true;
    }

    private sealed class FakeTransaction : IEfTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey { get; set; }
        public IsolationLevel? IsolationLevel { get; set; }
        public DbConnection Connection => throw new NotSupportedException();
        public DbTransaction DbTransaction => throw new NotSupportedException();
        public bool IsRollbackOnly { get; private set; }
        public Exception? RollbackReason { get; private set; }
        public EfTransactionCompletionState State { get; set; } = EfTransactionCompletionState.Active;
        public Exception? CheckpointFailure { get; set; }

        public void MarkRollbackOnly(Exception? reason = null)
        {
            IsRollbackOnly = true;
            RollbackReason ??= reason;
        }

        public void Enlist(DbContext dbContext) => throw new NotSupportedException();

        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CheckpointFailure is null ? Either<Exception, Unit>.Right(Unit.Default) : Either<Exception, Unit>.Left(CheckpointFailure));
    }

    private sealed class FakeCoordinator : IEfTransactionCoordinator
    {
        public FakeTransaction Transaction { get; } = new();
        public Exception? Failure { get; init; }
        public EfTransactionOptions? ReceivedOptions { get; private set; }
        public IEfTransaction? CurrentTransaction => null;

        public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
            EfTransactionOptions options,
            Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action,
            CancellationToken cancellationToken = default)
        {
            ReceivedOptions = options;
            Transaction.StoreKey = options.StoreKey;
            Transaction.IsolationLevel = options.IsolationLevel;
            var result = await action(Transaction, cancellationToken);
            return Failure is null ? result : Either<Exception, TResult>.Left(Failure);
        }

        public Task<Either<Exception, Unit>> ExecuteInTransactionAsync(
            EfTransactionOptions options,
            Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action,
            CancellationToken cancellationToken = default) =>
            ExecuteInTransactionAsync<Unit>(options, action, cancellationToken);

        public void EnlistDbContext(DbContext dbContext, string? storeKey = null) => throw new NotSupportedException();

        public void EnsureEnlisted(DbContext dbContext, string? storeKey = null) => throw new NotSupportedException();

        public bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState) => false;
    }
}

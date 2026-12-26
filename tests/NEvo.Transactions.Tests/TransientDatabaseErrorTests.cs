using System.Data.Common;
using LanguageExt;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;

namespace NEvo.Transactions.Tests;

/// <summary>Which database errors the EF transaction provider and the engine call transient, with and without a rule of the application.</summary>
public class TransientDatabaseErrorTests
{
    private const int Listed = 1205;

    private sealed class DatabaseError(int number, bool isTransient = false) : DbException("database error")
    {
        public int Number { get; } = number;
        public override bool IsTransient => isTransient;
    }

    private sealed class DerivedInvalidOperation(Exception inner) : InvalidOperationException("derived", inner);

    /// <summary>The shapes in which a database error arrives, the API draft lists the wrapped ones.</summary>
    private static readonly Dictionary<string, Func<DbException, Exception>> Shapes = new()
    {
        ["bare"] = e => e,
        ["in DbUpdateException"] = e => new DbUpdateException("save", e),
        ["wrapped"] = e => new InvalidOperationException("retry strategy", e),
        ["wrapped with DbUpdateException"] = e => new InvalidOperationException("retry strategy", new DbUpdateException("save", e)),
        ["wrapped twice"] = e => new InvalidOperationException("outer", new InvalidOperationException("inner", e))
    };

    /// <summary>Errors that never become transient through a rule, with a database error inside.</summary>
    private static readonly Dictionary<string, Func<DbException, Exception>> Excluded = new()
    {
        ["guarantee"] = e => new TransactionGuaranteeException("guarantee", e),
        ["configuration"] = e => new TransactionConfigurationException("configuration", e),
        ["duplicate"] = e => new DuplicateMessageProcessingException(Guid.NewGuid(), null, "duplicate", e),
        ["derived"] = e => new DerivedInvalidOperation(e),
        ["disposed"] = e => new ObjectDisposedException("disposed", e),
        ["cancellation"] = e => new OperationCanceledException("cancelled", e),
        ["uncertain commit"] = e => new TransactionCommitOutcomeUncertainException(Guid.NewGuid(), "uncertain", e),
        ["concurrency"] = e => new DbUpdateConcurrencyException("concurrency", e)
    };

    public static TheoryData<string> ShapeNames => new(Shapes.Keys);

    public static TheoryData<string> ExcludedNames => new(Excluded.Keys);

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public async Task WithoutARule_OnlyAnErrorThatSaysSoItselfAndIsNotWrappedIsTransient(string shape)
    {
        var wrapped = shape.StartsWith("wrapped", StringComparison.Ordinal);

        await AssertAsync(Shapes[shape](new DatabaseError(Listed)), provider: false, engine: false);
        await AssertAsync(Shapes[shape](new DatabaseError(Listed, isTransient: true)), provider: !wrapped, engine: !wrapped);
    }

    [Theory]
    [MemberData(nameof(ExcludedNames))]
    public async Task WithoutARule_AnExcludedErrorIsNotTransient(string excluded)
    {
        var error = Excluded[excluded](new DatabaseError(Listed, isTransient: true));

        await AssertAsync(error, provider: false, engine: false);
        await AssertAsync(new InvalidOperationException("retry strategy", error), provider: false, engine: false);
    }

    [Fact]
    public async Task WithoutARule_AnAbortedTransactionIsReadByTheProviderAsItsReason_AndNeverRetried()
    {
        var error = new TransactionAbortedException(Guid.NewGuid(), "aborted", new DatabaseError(Listed, isTransient: true));

        await AssertAsync(error, provider: true, engine: false);
    }

    [Fact]
    public async Task WithoutARule_AWrappedErrorDoesNotReachShouldRetry()
    {
        var error = new InvalidOperationException("retry strategy", new DatabaseError(Listed));

        (await AttemptsAsync(error, [], shouldRetry: true)).Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public async Task WithARule_TheListedErrorIsTransientInEveryShape(string shape)
    {
        await AssertAsync(Shapes[shape](new DatabaseError(Listed)), provider: true, engine: true, Rule(Listed));
        await AssertAsync(Shapes[shape](new DatabaseError(1)), provider: false, engine: false, Rule(Listed));
    }

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public async Task WithARule_AnErrorThatSaysSoItselfStaysTransient_UnlessItIsWrapped(string shape)
    {
        var wrapped = shape.StartsWith("wrapped", StringComparison.Ordinal);

        await AssertAsync(Shapes[shape](new DatabaseError(1, isTransient: true)), provider: !wrapped, engine: !wrapped, Rule(Listed));
    }

    [Theory]
    [MemberData(nameof(ExcludedNames))]
    public async Task WithARule_AnExcludedErrorIsStillNotTransient(string excluded)
    {
        var error = Excluded[excluded](new DatabaseError(Listed));

        await AssertAsync(error, provider: false, engine: false, Rule(Listed));
        await AssertAsync(new InvalidOperationException("retry strategy", error), provider: false, engine: false, Rule(Listed));
    }

    [Fact]
    public async Task WithARule_TheReasonOfAnAbortedTransactionIsReadAsBefore()
    {
        var error = new TransactionAbortedException(Guid.NewGuid(), "aborted", new DatabaseError(Listed));

        await AssertAsync(error, provider: false, engine: false, Rule(Listed));
    }

    [Fact]
    public async Task RulesOfSeveralCallsAddUp()
    {
        Action<EfTransactionBuilder>[] rules = [Rule(1), Rule(2)];

        await AssertAsync(new DatabaseError(1), provider: true, engine: true, rules);
        await AssertAsync(new DatabaseError(2), provider: true, engine: true, rules);
        await AssertAsync(new DatabaseError(3), provider: false, engine: false, rules);
    }

    private static Action<EfTransactionBuilder> Rule(int number) => b => b.TreatAsTransient(e => e is DatabaseError error && error.Number == number);

    private static async Task AssertAsync(Exception error, bool provider, bool engine, params Action<EfTransactionBuilder>[] rules)
    {
        await using var harness = new Harness();
        foreach (var rule in rules)
        {
            harness.Services.AddEntityFrameworkTransactions(rule);
        }

        await using var scope = harness.Start().CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<ITransactionProvider>()
            .IsTransientFailure(error, TransactionCompletionState.RolledBack)
            .Should().Be(provider, "that is the answer of the provider for {0}", error);
        (await AttemptsAsync(error, rules)).Should().Be(engine ? 4 : 1, "that is how often the engine runs work that fails with {0}", error);
    }

    /// <summary>How often the engine runs work that always fails with <paramref name="error"/>, with three retries allowed.</summary>
    private static async Task<int> AttemptsAsync(Exception error, Action<EfTransactionBuilder>[] rules, bool shouldRetry = false)
    {
        await using var harness = new Harness();
        foreach (var rule in rules)
        {
            harness.Services.AddEntityFrameworkTransactions(rule);
        }

        await using var scope = harness.Start(o =>
        {
            if (shouldRetry)
            {
                o.Retry.ShouldRetry = (_, _) => true;
            }
        }).CreateAsyncScope();
        var attempts = 0;

        await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled),
            (_, _) =>
            {
                attempts++;
                return Task.FromResult<Either<Exception, Unit>>(error);
            });

        return attempts;
    }
}

namespace NEvo.Transactions.Tests;

public sealed class ConcurrencyConflictTests
{
    private sealed class DerivedConflict() : ConcurrencyConflictException("derived");

    [Fact]
    public void TheConflictIsAnInvalidOperationWithTheGeneralMessage()
    {
        var conflict = new ConcurrencyConflictException();

        conflict.Should().BeAssignableTo<InvalidOperationException>();
        conflict.Message.Should().Be("The data was changed meanwhile. Look again and repeat.");
        ConcurrencyConflictException.Code.Should().Be("concurrency-conflict");
    }

    [Fact]
    public void Find_ReturnsAConflictThroughCausesAndAggregatesOfOneError()
    {
        var conflict = new DerivedConflict();

        ConcurrencyConflictException.Find(conflict).Should().BeSameAs(conflict);
        ConcurrencyConflictException.Find(new Exception("wrapper", conflict)).Should().BeSameAs(conflict);
        ConcurrencyConflictException.Find(new AggregateException(conflict)).Should().BeSameAs(conflict);
        ConcurrencyConflictException.Find(new AggregateException(new Exception("wrapper", new AggregateException(conflict))))
            .Should().BeSameAs(conflict);
        ConcurrencyConflictException.Find(new TransactionAbortedException(Guid.NewGuid(), "aborted", conflict)).Should().BeSameAs(conflict);
        ConcurrencyConflictException.Find(new Exception("403 inside", new Exception("x", conflict))).Should().BeSameAs(conflict);
    }

    [Fact]
    public void Find_ReturnsTheOutermostConflict()
    {
        var outer = new ConcurrencyConflictException("outer", new DerivedConflict());

        ConcurrencyConflictException.Find(outer).Should().BeSameAs(outer);
    }

    [Fact]
    public void Find_ReturnsNull_WhenTheAnswerIsNotDecidedByAConflict()
    {
        var conflict = new ConcurrencyConflictException();

        ConcurrencyConflictException.Find(null).Should().BeNull();
        ConcurrencyConflictException.Find(new Exception("no cause")).Should().BeNull();
        ConcurrencyConflictException.Find(new UnauthorizedAccessException("403", conflict)).Should().BeNull();
        ConcurrencyConflictException.Find(new Exception("wrapper", new UnauthorizedAccessException("403", conflict))).Should().BeNull();
        ConcurrencyConflictException.Find(new TransactionCommitOutcomeUncertainException(Guid.NewGuid(), "uncertain", conflict)).Should().BeNull();
        ConcurrencyConflictException.Find(new AggregateException(conflict, new ConcurrencyConflictException())).Should().BeNull();
        ConcurrencyConflictException.Find(new AggregateException(conflict, new Exception("other"))).Should().BeNull();
        ConcurrencyConflictException.Find(new Exception("wrapper", new AggregateException(conflict, new Exception("other")))).Should().BeNull();
        ConcurrencyConflictException.Find(new AggregateException()).Should().BeNull();
    }

    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(false, false, 1)]
    [InlineData(true, true, 1)]
    public async Task OnlyExactlyTheGeneralConflictIsRetried_WhenConflictRetryIsOn(bool retryOnConflict, bool derived, int expectedCalls)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(o => o.Retry.RetryOnConcurrencyConflict = retryOnConflict).CreateAsyncScope();
        var calls = 0;
        Work work = (_, _) =>
        {
            Outcome conflict = derived ? new DerivedConflict() : new ConcurrencyConflictException();
            return Task.FromResult(++calls == 1 ? conflict : WorkExtensions.Ok);
        };

        var result = await scope.ServiceProvider.Dispatch(new RequiredRetryProbe(work));

        result.IsRight.Should().Be(expectedCalls == 2);
        calls.Should().Be(expectedCalls);
    }

    [Fact]
    public void OutdatedVersionException_WhenConstructed_DerivesFromConcurrencyConflictAndIsFoundByFind()
    {
        // Arrange
        var conflict = new OutdatedVersionException();

        // Act
        var found = ConcurrencyConflictException.Find(new Exception("wrapper", conflict));

        // Assert
        conflict.Should().BeAssignableTo<ConcurrencyConflictException>();
        conflict.Message.Should().Be("The data was changed meanwhile. Look again and repeat.");
        found.Should().BeSameAs(conflict);
    }

    [Fact]
    public async Task Execute_WhenWorkReturnsOutdatedVersionWithConflictRetryEnabled_NeverRetries()
    {
        // Arrange
        await using var harness = new Harness();
        await using var scope = harness.Start(o => o.Retry.RetryOnConcurrencyConflict = true).CreateAsyncScope();
        var calls = 0;
        Work work = (_, _) =>
        {
            calls++;
            return Task.FromResult<Outcome>(new OutdatedVersionException());
        };

        // Act
        var result = await scope.ServiceProvider.Dispatch(new RequiredRetryProbe(work));

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<OutdatedVersionException>();
        calls.Should().Be(1);
    }
}

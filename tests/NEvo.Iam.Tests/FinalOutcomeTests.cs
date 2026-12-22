using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Messaging.Transactions;
using static NEvo.Iam.Tests.TestHandlers;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

/// <summary>Final outcome, outcome tree and failure audit (T14, T15, T24, T25, T29, T31).</summary>
public sealed class FinalOutcomeTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();

    public Task InitializeAsync()
    {
        _host.WithMessaging().WithIam().Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private List<AuditRecord> Successes(string action)
        => _host.Audits().Where(a => a.Outcome == AuditOutcome.Succeeded && a.Action == action).ToList();

    private static string Describe(Either<Exception, Unit> result) => result.Match(_ => "Right", e => e.ToString());

    [Fact]
    public async Task T14_RetryAfterFlushedTransientFailureCommitsWithoutAFailureRecordForTheFirstAttempt()
    {
        var attempts = 0;
        var result = await _host.Dispatch(new RetryWork(async s =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            s.AddRole("r1");
            s.Record("P");
            await s.Db.SaveChangesAsync(s.Token);
            return attempt == 1 ? new TimeoutException("transient") : Unit.Default;
        }));

        result.IsRight.Should().BeTrue(Describe(result));
        attempts.Should().Be(2);
        _host.Roles().Select(r => r.Id).Should().Equal("r1");
        Successes("P").Should().ContainSingle();
        _host.Failures().Should().BeEmpty();
    }

    [Theory]
    [InlineData(CommitFault.CommitThenThrow)]
    [InlineData(CommitFault.ThrowWithoutCommit)]
    [InlineData(CommitFault.CancelDuringCommit)]
    public async Task T15_CommitFaultIsOutcomeUnknownNeverFailed(CommitFault fault)
    {
        using var cancellation = new CancellationTokenSource();
        _host.Commits.Arm(fault, cancellation);
        Guid id = default;

        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.commit-fault", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
            {
                var log = inner.GetRequiredService<IAuditLog>();
                id = log.Current.Match(c => c.OperationId, () => Guid.Empty);
                inner.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "r1", Name = "x" });
                log.Record(new AuditEvent("P"));
                return Ok();
            }, cancellation.Token);

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<NEvo.Transactions.TransactionCommitOutcomeUncertainException>());
        _host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.Failed);

        if (fault == CommitFault.CommitThenThrow)
        {
            _host.Roles().Should().ContainSingle();
            Successes("P").Should().ContainSingle().Which.OperationId.Should().Be(id);
            _host.Failures().Should().BeEmpty("the success record with the OperationId was found");
        }
        else
        {
            _host.Roles().Should().BeEmpty();
            var unknown = _host.Failures().Should().ContainSingle().Subject;
            unknown.Outcome.Should().Be(AuditOutcome.OutcomeUnknown);
            unknown.OperationId.Should().Be(id);
            unknown.ReasonCode.Should().Be("commit-uncertain");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task T24_RetryWithNestedOperationsKeepsOnlyTheLastAttempt(bool exhausted)
    {
        var attempts = 0;
        var outerIds = new ConcurrentQueue<Guid>();
        var innerIds = new ConcurrentQueue<Guid>();
        var result = await _host.Dispatch(new RetryWork(async s =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            outerIds.Enqueue(s.OperationId);
            s.AddRole("a");
            s.Record("A");
            var nested = await s.Dispatch(new Work(n =>
            {
                innerIds.Enqueue(n.OperationId);
                n.AddGrant("a");
                n.Record("B");
                return Ok();
            }));
            if (nested.IsLeft)
                return nested;
            await s.Db.SaveChangesAsync(s.Token);
            return exhausted || attempt == 1 ? new TimeoutException("transient") : Unit.Default;
        }));

        if (!exhausted)
        {
            result.IsRight.Should().BeTrue(Describe(result));
            attempts.Should().Be(2);
            var a = Successes("A").Should().ContainSingle().Subject;
            var b = Successes("B").Should().ContainSingle().Subject;
            a.OperationId.Should().Be(outerIds.Last());
            b.OperationId.Should().Be(innerIds.Last());
            b.ParentOperationId.Should().Be(a.OperationId);
            a.OperationId.Should().NotBe(outerIds.First());
            _host.Failures().Should().BeEmpty();
        }
        else
        {
            result.IsLeft.Should().BeTrue();
            attempts.Should().Be(3);
            _host.Roles().Should().BeEmpty();
            var failures = _host.Failures();
            failures.Should().HaveCount(2);
            var a = failures.Should().ContainSingle(f => f.OperationId == outerIds.Last()).Subject;
            var b = failures.Should().ContainSingle(f => f.OperationId == innerIds.Last()).Subject;
            a.Outcome.Should().Be(AuditOutcome.Failed);
            a.ReasonCode.Should().Be("timeout");
            b.Outcome.Should().Be(AuditOutcome.Failed);
            b.ReasonCode.Should().Be("rolled-back-with-enclosing");
            b.ParentOperationId.Should().Be(a.OperationId);
        }
    }

    [Theory]
    [InlineData(CommitFault.CommitThenThrow)]
    [InlineData(CommitFault.ThrowWithoutCommit)]
    public async Task T25_UncertainCommitIsReconciledPerOperationIdInAFreshScope(CommitFault fault)
    {
        Guid outer = default, inner = default;
        _host.Commits.Arm(fault);
        var result = await _host.Dispatch(new Work(async s =>
        {
            outer = s.OperationId;
            s.AddRole("a");
            s.Record("A");
            return await s.Dispatch(new Work(n =>
            {
                inner = n.OperationId;
                n.AddGrant("a");
                n.Record("B");
                return Ok();
            }));
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<TransactionCommitOutcomeUncertainException>());
        _host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.Failed);

        if (fault == CommitFault.CommitThenThrow)
        {
            Successes("A").Single().OperationId.Should().Be(outer);
            Successes("B").Single().OperationId.Should().Be(inner);
            _host.Failures().Should().BeEmpty();
        }
        else
        {
            var unknown = _host.Failures();
            unknown.Should().HaveCount(2).And.OnlyContain(f => f.Outcome == AuditOutcome.OutcomeUnknown);
            unknown.Select(f => f.OperationId).Should().BeEquivalentTo([outer, inner]);
            unknown.Single(f => f.OperationId == inner).ParentOperationId.Should().Be(outer);
        }
    }

    [Fact]
    public async Task T29_ParallelSiblingsAreAllKept()
    {
        var result = await _host.Publish(new SiblingsHappened(
            First: s =>
            {
                s.AddRole("s1");
                s.Record("S1");
                return Ok();
            },
            Second: s =>
            {
                s.AddRole("s2");
                return Fail(new ValidationException("rejected"));
            }));

        result.IsLeft.Should().BeTrue();
        _host.Roles().Select(r => r.Id).Should().Equal("s1");
        Successes("S1").Should().ContainSingle();
        var failure = _host.Failures().Should().ContainSingle().Subject;
        failure.Operation.Should().Be("test.second-sibling");
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.ReasonCode.Should().Be("validation");
    }

    [Fact]
    public async Task T29_CommittedRequiresNewChildSurvivesItsFailedParent()
    {
        Guid parent = default, child = default;
        var result = await _host.Dispatch(new Work(async s =>
        {
            parent = s.OperationId;
            var nested = await s.Dispatch(new IsolatedWork(r =>
            {
                child = r.OperationId;
                r.AddRole("r");
                r.Record("R");
                return Ok();
            }));
            nested.IsRight.Should().BeTrue(Describe(nested));
            s.AddRole("c");
            s.Record("C");
            return new ValidationException("parent fails");
        }));

        result.IsLeft.Should().BeTrue();
        _host.Roles().Select(r => r.Id).Should().Equal("r");
        Successes("R").Should().ContainSingle().Which.OperationId.Should().Be(child);
        Successes("C").Should().BeEmpty();
        var failure = _host.Failures().Should().ContainSingle().Subject;
        failure.OperationId.Should().Be(parent);
        failure.ReasonCode.Should().Be("validation");
    }

    [Fact]
    public async Task T29_ParentRetryDiscardsOnlyItsOwnEarlierAttempts()
    {
        var attempts = 0;
        var result = await _host.Dispatch(new RetryWork(async s =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            var nested = await s.Dispatch(new IsolatedWork(r =>
            {
                r.AddRole($"r{attempt}");
                r.Record("R");
                return Ok();
            }));
            nested.IsRight.Should().BeTrue(Describe(nested));
            if (attempt == 1)
                return new TimeoutException("transient");

            s.AddRole("c");
            s.Record("C");
            return Unit.Default;
        }));

        result.IsRight.Should().BeTrue(Describe(result));
        _host.Roles().Select(r => r.Id).Should().Equal("c", "r1", "r2");
        Successes("R").Should().HaveCount(2);
        Successes("C").Should().ContainSingle();
        _host.Failures().Should().BeEmpty();
    }

    [Theory]
    [InlineData(CommitFault.None)]
    [InlineData(CommitFault.CommitThenThrow)]
    [InlineData(CommitFault.ThrowWithoutCommit)]
    public async Task T31_ParentRetryWithAnIndependentFailedChildRecordsTheChildExactlyOnce(CommitFault childCommitFault)
    {
        var attempts = 0;
        var childIds = new ConcurrentQueue<Guid>();
        if (childCommitFault == CommitFault.None)
            _host.Faults.FailAuditInserts();
        else
            _host.Commits.Arm(childCommitFault);

        var result = await _host.Dispatch(new RetryWork(async s =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            var child = await s.Dispatch(new IsolatedWork(k =>
            {
                childIds.Enqueue(k.OperationId);
                k.AddRole($"k{attempt}");
                k.Record("K");
                return Ok();
            }));
            child.IsLeft.Should().Be(attempt == 1, "only attempt 1's child fails");

            s.AddRole("p");
            s.Record("P");
            await s.Db.SaveChangesAsync(s.Token);
            return attempt == 1 ? new TimeoutException("unrelated transient") : Unit.Default;
        }));

        result.IsRight.Should().BeTrue(Describe(result));
        attempts.Should().Be(2);
        var firstChild = childIds.First();
        var failures = _host.Failures();

        switch (childCommitFault)
        {
            case CommitFault.None:
                _host.Roles().Select(r => r.Id).Should().Equal("k2", "p");
                failures.Should().ContainSingle().Which.Should().Match<AuditRecord>(f =>
                    f.OperationId == firstChild && f.Outcome == AuditOutcome.Failed && f.ReasonCode == "audit-write-failed");
                break;
            case CommitFault.CommitThenThrow:
                _host.Roles().Select(r => r.Id).Should().Equal("k1", "k2", "p");
                failures.Should().BeEmpty("the committed child's success record is found by its OperationId");
                break;
            default:
                _host.Roles().Select(r => r.Id).Should().Equal("k2", "p");
                failures.Should().ContainSingle().Which.Should().Match<AuditRecord>(f =>
                    f.OperationId == firstChild && f.Outcome == AuditOutcome.OutcomeUnknown);
                break;
        }

        Successes("P").Should().ContainSingle();
        Successes("K").Select(k => k.OperationId).Should().Contain(childIds.Last());
        failures.Should().NotContain(f => f.Operation == "test.retry-work");
    }
}

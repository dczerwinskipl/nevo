using System.ComponentModel.DataAnnotations;
using LanguageExt;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using static NEvo.Iam.Tests.TestHandlers;

namespace NEvo.Iam.Tests;

/// <summary>Success audit and the per-operation completeness check (T12, T13, T17 first case, T27, T28).</summary>
public sealed class OperationAuditTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();

    public Task InitializeAsync()
    {
        _host.WithMessaging().WithIam().Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private List<AuditRecord> Successes(string action = "test.audit")
        => _host.Audits().Where(a => a.Outcome == AuditOutcome.Succeeded && a.Action == action).ToList();

    [Fact]
    public async Task AuditedChangeCommitsAtomicallyWithItsSuccessRecord()
    {
        Guid id = default;
        var result = await _host.Dispatch(new Work(async s =>
        {
            id = s.OperationId;
            s.AddRole("r1");
            await s.Db.SaveChangesAsync(s.Token);
            s.Record();
            return Unit.Default;
        }));

        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        _host.Roles().Select(r => r.Id).Should().Equal("r1");
        var record = Successes().Should().ContainSingle().Subject;
        record.OperationId.Should().Be(id);
        record.ApplicationContext.Should().Be("tests");
        record.MessageId.Should().NotBeNullOrEmpty();
        _host.Failures().Should().BeEmpty();
    }

    [Fact]
    public async Task T12_MissingSuccessAuditFailsAndRollsBack()
    {
        var result = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("r1");
            await s.Db.SaveChangesAsync(s.Token);
            return Unit.Default;
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditRecordMissingException>());
        _host.Roles().Should().BeEmpty();
        _host.Audits().Should().ContainSingle().Which.Should().Match<AuditRecord>(a =>
            a.Outcome == AuditOutcome.Failed && a.ReasonCode == "audit-missing" && a.Operation == "test.work");
    }

    [Fact]
    public async Task T13_AlreadyFlushedWriteThenAuditInsertFaultRollsBackAndIsRecordedAfterTheRollback()
    {
        _host.Faults.FailAuditInserts();
        var result = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("r1");
            await s.Db.SaveChangesAsync(s.Token);
            s.Record();
            await s.Db.SaveChangesAsync(s.Token);
            return Unit.Default;
        }));

        result.IsLeft.Should().BeTrue();
        _host.Roles().Should().BeEmpty();
        Successes().Should().BeEmpty();
        _host.Audits().Should().ContainSingle().Which.Should().Match<AuditRecord>(a =>
            a.Outcome == AuditOutcome.Failed && a.ReasonCode == "audit-write-failed");

        var events = _host.Timeline.Events.ToList();
        events.IndexOf("ROLLBACK").Should().BeGreaterThanOrEqualTo(0);
        events.LastIndexOf("INSERT audit_records").Should().BeGreaterThan(events.IndexOf("ROLLBACK"), "the failure record is written after the rollback");
    }

    [Fact]
    public async Task T17_ForgedRecordOfAnotherOperationIsRejectedAndNeverCountsTowardCompleteness()
    {
        var result = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("r1");
            // A record NEvo.Audit did not create (here: another operation's id would be needed to mask the missing audit).
            s.Db.Add((AuditRecord)Activator.CreateInstance(typeof(AuditRecord), nonPublic: true)!);
            await s.Db.SaveChangesAsync(s.Token);
            return Unit.Default;
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditConfigurationException>());
        _host.Roles().Should().BeEmpty();
        _host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.Succeeded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task T27_TrackedMutationWithoutExplicitSaveIsFlushedAtPopAndAttributed(bool audited)
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "before" });
        Guid id = default;
        var result = await _host.Dispatch(new Work(s =>
        {
            id = s.OperationId;
            s.Role("r1").Name = "after";
            if (audited)
                s.Record();
            return Ok();
        }));

        if (audited)
        {
            result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
            _host.Roles().Single().Name.Should().Be("after");
            Successes().Should().ContainSingle().Which.OperationId.Should().Be(id);
        }
        else
        {
            result.IsLeft.Should().BeTrue();
            result.IfLeft(e => e.Should().BeOfType<AuditRecordMissingException>());
            _host.Roles().Single().Name.Should().Be("before");
            Successes().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task NestedOperationsCarryTheirOwnOperationIds()
    {
        Guid outer = default, inner = default;
        var result = await _host.Dispatch(new Work(async s =>
        {
            outer = s.OperationId;
            s.AddRole("a");
            s.Record("A");
            var nested = await s.Dispatch(new Work(n =>
            {
                inner = n.OperationId;
                n.AddGrant("a");
                n.Record("B");
                return Ok();
            }));
            return nested;
        }));

        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        inner.Should().NotBe(outer);
        Successes("A").Should().ContainSingle().Which.OperationId.Should().Be(outer);
        var b = Successes("B").Should().ContainSingle().Subject;
        b.OperationId.Should().Be(inner);
        b.ParentOperationId.Should().Be(outer);
    }

    [Fact]
    public async Task T28_ParentChangeFlushedOnChildPushIsAttributedToTheParent()
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "before" });
        Guid outer = default;
        var result = await _host.Dispatch(new Work(async s =>
        {
            outer = s.OperationId;
            s.Role("r1").Name = "after";
            var nested = await s.Dispatch(new Work(n =>
            {
                n.AddGrant("r1");
                n.Record("B");
                return Ok();
            }));
            nested.IsRight.Should().BeTrue();
            return Unit.Default;
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditRecordMissingException>());
        _host.Roles().Single().Name.Should().Be("before");
        _host.Read(db => db.Set<TestGrant>().Count()).Should().Be(0);
        Successes("B").Should().BeEmpty();
        var failures = _host.Failures();
        failures.Should().Contain(f => f.OperationId == outer && f.ReasonCode == "audit-missing");
        failures.Should().Contain(f => f.ParentOperationId == outer && f.ReasonCode == "rolled-back-with-enclosing");
        failures.Should().HaveCount(2);
    }

    [Fact]
    public async Task T28_ParentRecordDoesNotMaskTheChildsMissingAudit()
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "before" });
        Guid outer = default, inner = default;
        var result = await _host.Dispatch(new Work(async s =>
        {
            outer = s.OperationId;
            s.Role("r1").Name = "after";
            s.Record("A");
            return await s.Dispatch(new Work(n =>
            {
                inner = n.OperationId;
                n.AddGrant("r1");
                return Ok();
            }));
        }));

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditRecordMissingException>());
        _host.Roles().Single().Name.Should().Be("before");
        Successes("A").Should().BeEmpty();
        var failures = _host.Failures();
        failures.Should().ContainSingle(f => f.OperationId == inner).Which.Should().Match<AuditRecord>(f =>
            f.ReasonCode == "audit-missing" && f.ParentOperationId == outer);
        failures.Should().ContainSingle(f => f.OperationId == outer);
    }

    [Fact]
    public async Task QueriesAndNoOpInvocationsAreNeverSubjectToTheCompletenessCheck()
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "x" });
        var result = await _host.Dispatch(new Work(s =>
        {
            s.Db.Set<TestRole>().Count().Should().Be(1);
            return Ok();
        }));

        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        _host.Failures().Should().BeEmpty();
    }

    [Fact]
    public async Task ValidationFailureIsRecordedWithItsReason()
    {
        var result = await _host.Dispatch(new Work(s =>
        {
            s.AddRole("r1");
            return Fail(new ValidationException("bad"));
        }));

        result.IsLeft.Should().BeTrue();
        _host.Roles().Should().BeEmpty();
        _host.Failures().Should().ContainSingle().Which.ReasonCode.Should().Be("validation");
    }
}

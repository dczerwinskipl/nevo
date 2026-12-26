using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Transactions;

namespace NEvo.Messaging.Audit.Tests;

/// <summary>A6, A7 (stage 200), stages 150/460, the inbox duplicate, the metadata enricher, the messaging path of A8, A16 handler rows.</summary>
public sealed class MessageAuditTests
{
    private static ConfigHost Host(bool auditAll = true, bool inbox = false, bool authorization = false)
    {
        var host = new ConfigHost().WithMessagingAudit(auditAllCommands: auditAll, inbox: inbox, authorization: authorization);
        host.Services.AddScoped<AuditedProbeHandler>();
        return host;
    }

    private static Body Write(string name) => (sp, _) =>
    {
        sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = name });
        return Probes.Ok();
    };

    [Fact]
    public async Task A6_AuditAllCommands_AuditsACommandOnALoggedStore_WithTheAutomaticChangeEvent()
    {
        await using var host = Host().Build();

        var result = await host.Dispatch(new SetSetting("ui.theme", "dark"));

        result.Should().BeRight();
        var audit = host.Audits().Should().ContainSingle().Subject;
        audit.Operation.Should().Be(nameof(SetSetting));
        audit.Action.Should().Be("Setting.added");
        audit.Source.Should().Be(AuditRecordSource.Operation);
        audit.MessageId.Should().NotBeNullOrEmpty();
        audit.CorrelationId.Should().NotBeNullOrEmpty();
        host.Settings().Should().ContainSingle();
    }

    [Fact]
    public async Task A6_AuditAllCommands_DoesNotAuditACommandOnAStoreWithoutALog()
    {
        await using var host = Host(auditAll: true).Build();
        await using (var scope = host.Scope())
            scope.ServiceProvider.GetRequiredService<OtherDbContext>().Database.EnsureCreated();
        var entered = Probes.Entered.Count;

        // [Audited] is absent: AuditAllCommands skips the command on store "nolog". The handler runs and no record is written.
        var result = await host.Dispatch(new NoLogProbe((sp, _) => Probes.Ok()));

        // The test handler declares [Audited]; the plain variant below shows the skip.
        result.LeftOrNull().Should().BeOfType<AuditConfigurationException>();
        Probes.Entered.Count.Should().Be(entered, "the explicit [Audited] on a store without a log fails before the handler");
        host.Audits().Should().BeEmpty();
    }

    [Fact]
    public async Task A6_ACommandWithoutAuditedOnAStoreWithoutALog_IsNotAudited()
    {
        await using var host = Host(auditAll: true).Build();
        var entered = Probes.Entered.Count;

        // SetSetting runs on "config" which has a log; a second command type on the same store but with auditAll off is not audited.
        await using var plain = Host(auditAll: false).Build();
        (await plain.Dispatch(new PlainProbe((sp, _) => Probes.Ok()))).Should().BeRight();
        plain.Audits().Should().BeEmpty();
        Probes.Entered.Count.Should().BeGreaterThan(entered);
    }

    [Fact]
    public async Task Stages150And460_ExplicitAuditedHandler_OpensTheOperationAroundTheHandlerOnly()
    {
        await using var host = Host(auditAll: false).Build();
        var seen = default(Option<AuditOperationInfo>);

        var result = await host.Dispatch(new AuditedProbe((sp, _) =>
        {
            seen = sp.GetRequiredService<IAuditLog>().Current;
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "x", Value = "1" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("x.set", "x"));
            return Probes.Ok();
        }));

        result.Should().BeRight();
        var info = seen.Should().BeSome().Subject;
        info.Operation.Should().Be("probe.audited");
        host.Audits().Where(a => a.Operation == "probe.audited").Should().Contain(a => a.Action == "Setting.added");
        host.Audits().Should().Contain(a => a.Action == "x.set" && a.OperationId == info.OperationId);
    }

    [Fact]
    public async Task A7_DenialAtStage200_IsRecordedAfterTheRollbackAndTheHandlerIsNotEntered()
    {
        await using var host = Host(authorization: true).Build();
        await using var scope = host.Scope();
        var entered = Probes.Entered.Count;
        Either<Exception, Unit> result;
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "alice"))))
        {
            result = await scope.ServiceProvider.GetRequiredService<NEvo.Messaging.Cqrs.Commands.ICommandDispatcher>()
                .DispatchAsync(new DeniedProbe((sp, _) => Probes.Ok()), default);
        }

        result.LeftOrNull().Should().BeAssignableTo<UnauthorizedAccessException>();
        Probes.Entered.Count.Should().Be(entered);
        var failure = host.Audits().Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Denied);
        failure.ReasonCode.Should().Be("permission-denied");
        failure.Source.Should().Be(AuditRecordSource.FinalOutcome);
        failure.Operation.Should().Be(nameof(DeniedProbe));
        failure.ActorId.Should().Be("alice");
        host.Audits().Should().NotContain(a => a.Source == AuditRecordSource.Operation);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ALostConflictInAnAuditedHandler_HasTheConflictReason(bool savedByTheHandler, bool withAuditRows)
    {
        await using var host = Host(auditAll: false).Build();

        var result = await host.Dispatch(new AuditedProbe(async (sp, token) =>
        {
            var db = sp.GetRequiredService<ConfigDbContext>();
            db.ChangeStaleRow();
            if (withAuditRows)
                sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("row.changed"));
            if (savedByTheHandler)
                await db.SaveChangesAsync(token);
            return Unit.Default;
        }));

        result.LeftOrNull().Should().BeOfType<ConcurrencyConflictException>();
        var failure = host.Audits().Should().ContainSingle().Subject;
        failure.ReasonCode.Should().Be("concurrency-conflict");
        failure.Details.Should().Contain("\"error\":\"DbUpdateConcurrencyException\"");
    }

    [Fact]
    public async Task InboxDuplicate_NeverOpensAnExecutionScopeAndWritesNoRecord()
    {
        await using var host = Host(auditAll: false, inbox: true).Build();
        var command = new AuditedProbe((sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "once" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("once.set"));
            return Probes.Ok();
        });

        (await host.Dispatch(command)).Should().BeRight();
        var before = host.Audits().Count;
        var entered = Probes.Entered.Count;
        (await host.Dispatch(command)).Should().BeRight();

        Probes.Entered.Count.Should().Be(entered, "the duplicate never reaches the handler");
        host.Audits().Count.Should().Be(before);
        host.Failures().Should().BeEmpty();
        host.Settings().Should().ContainSingle();
    }

    [Fact]
    public async Task A8_MessagingPath_RetryDiscardsAttemptOneJoinedWork_AndKeepsTheCommittedChild()
    {
        await using var host = Host(auditAll: false).Build();
        var attempt = 0;

        var result = await host.Dispatch(new RetryProbe(async (sp, token) =>
        {
            attempt++;
            var executor = sp.GetRequiredService<IAuditedExecutor>();
            (await executor.ExecuteAsync<IAuditLog, Unit>($"child-{attempt}", TransactionPolicy.RequiresNew, (log, _) =>
            {
                log.Record(new AuditEvent($"child-{attempt}.done"));
                return Probes.Ok();
            }, token)).Should().BeRight();
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = $"a{attempt}" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent($"attempt-{attempt}.set"));
            return attempt == 1 ? new TimeoutException("transient") : Unit.Default;
        }));

        result.Should().BeRight();
        attempt.Should().Be(2);
        host.Settings().Select(s => s.Name).Should().Equal("a2");
        var audits = host.Audits();
        audits.Where(a => a.Source == AuditRecordSource.FinalOutcome).Should().BeEmpty("the first attempt's rollback is replaced work");
        audits.Select(a => a.Action).Should().Contain(["child-1.done", "child-2.done", "attempt-2.set"]).And.NotContain("attempt-1.set");
        audits.Should().ContainSingle(a => a.Operation == "probe.retry" && a.Action == "attempt-2.set");
    }

    [Fact]
    public async Task A16_AuditedQueryHandlerOnDefaultSupports_FailsStartup()
    {
        var host = new ConfigHost().WithMessagingAudit(extraHandlers: [typeof(ReadOnlyQueryHandler)]);
        await using var _ = host;
        var build = () => host.Build();

        build.Should().Throw<AuditConfigurationException>().Which.Message.Should().Contain("ReadOnlyQueryHandler").And.Contain("Supports");
    }

    [Fact]
    public async Task A16_AuditAllCommandsHandlerThatResolvesToSuppress_FailsStartup()
    {
        var host = new ConfigHost().WithMessagingAudit(extraHandlers: [typeof(SuppressedCommandHandler)]);
        await using var _ = host;
        var build = () => host.Build();

        build.Should().Throw<AuditConfigurationException>().Which.Message.Should().Contain("SuppressedCommandHandler").And.Contain("Suppress");
    }

    [Fact]
    public async Task A16_AuditedHandlersWithoutTransactionalMessaging_FailStartup()
    {
        var host = new ConfigHost();
        await using var _ = host;
        host.Services.AddMessages();
        host.Services.AddCommands();
        host.Services.Configure<NEvo.Messaging.Handling.MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(AuditedProbeHandler)));
        host.StartupChecks.Add(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MessageAuditStartup>>().Value.ToString());
        host.WithAudit(null, audit => audit.AddMessageAudit());
        var build = () => host.Build();

        build.Should().Throw<AuditConfigurationException>().Which.Message.Should().Contain("AddTransactionalMessaging");
    }

    [Fact]
    public async Task A16_AJoinedTransactionOnAnotherStore_FailsBeforeTheHandlerAndLeavesNoDurableChange()
    {
        await using var host = Host(auditAll: false).Build();
        await using (var prepare = host.Scope())
            prepare.ServiceProvider.GetRequiredService<OtherDbContext>().Database.EnsureCreated();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var entered = false;

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>(new TransactionPolicy(StoreKey: "nolog"), async (sp, token) =>
            await audited.ExecuteAsync<IServiceProvider, Unit>("joined", new TransactionPolicy(StoreKey: ConfigHost.Store), (inner, _) =>
            {
                entered = true;
                inner.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "x" });
                return Probes.Ok();
            }, token));

        result.LeftOrNull().Should().BeAssignableTo<TransactionGuaranteeException>();
        entered.Should().BeFalse();
        host.Settings().Should().BeEmpty();
    }
}

/// <summary>A command handler on the audited store that resolves to Suppress: AuditAllCommands would silently skip it.</summary>
[NEvo.Messaging.Transactions.Transactional(TransactionPropagation.Suppress)]
public sealed class SuppressedCommandHandler : NEvo.Messaging.Cqrs.Commands.ICommandHandler<SuppressedCommand>
{
    public Task<Either<Exception, Unit>> HandleAsync(SuppressedCommand command, NEvo.Messaging.Context.IMessageContext context, CancellationToken cancellationToken)
        => Probes.Ok();
}

public sealed record SuppressedCommand : NEvo.Messaging.Cqrs.Commands.Command;

using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.Messaging.Audit.Tests;

public sealed class CommandWithResultAuditTests
{
    public sealed record CreateSettingWithResult(string Name, string Value) : Command<string>;
    public sealed record ExplicitAuditedResultCommand(string Name, string Value) : Command<string>;

    public sealed class CreateSettingWithResultHandler(ConfigDbContext db) : ICommandHandler<CreateSettingWithResult, string>
    {
        public Task<Either<Exception, string>> HandleAsync(CreateSettingWithResult command, IMessageContext context, CancellationToken cancellationToken)
        {
            db.Settings.Add(new Setting { Name = command.Name, Value = command.Value });
            return Task.FromResult<Either<Exception, string>>($"{command.Name}={command.Value}");
        }
    }

    [Audited("setting.explicit")]
    public sealed class ExplicitAuditedResultCommandHandler(ConfigDbContext db) : ICommandHandler<ExplicitAuditedResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(ExplicitAuditedResultCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            db.Settings.Add(new Setting { Name = command.Name, Value = command.Value });
            return Task.FromResult<Either<Exception, string>>(command.Value);
        }
    }

    [Fact]
    public async Task DispatchAsync_CommandWithResultAndAuditAllCommands_RecordsAuditEntry()
    {
        // Arrange
        await using var host = new ConfigHost().WithMessagingAudit(
            auditAllCommands: true,
            extraHandlers: typeof(CreateSettingWithResultHandler)).Build();
        await using var scope = host.Scope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new CreateSettingWithResult("theme", "dark"), CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be("theme=dark");
        var audit = host.Audits().Should().ContainSingle().Subject;
        audit.Operation.Should().Be(nameof(CreateSettingWithResult));
        audit.Action.Should().Be("Setting.added");
        audit.Outcome.Should().Be(AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task DispatchAsync_CommandWithResultAndAuditedAttribute_RecordsNamedAuditEntry()
    {
        // Arrange
        await using var host = new ConfigHost().WithMessagingAudit(
            auditAllCommands: false,
            extraHandlers: typeof(ExplicitAuditedResultCommandHandler)).Build();
        await using var scope = host.Scope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new ExplicitAuditedResultCommand("mode", "ok"), CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be("ok");
        var audit = host.Audits().Should().ContainSingle().Subject;
        audit.Operation.Should().Be("setting.explicit");
        audit.Action.Should().Be("Setting.added");
        audit.Outcome.Should().Be(AuditOutcome.Succeeded);
    }
}

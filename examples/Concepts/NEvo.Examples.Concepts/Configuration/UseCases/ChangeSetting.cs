using LanguageExt;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Configuration.Authorization;
using Shop.Configuration.Domain;
using Shop.Configuration.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Configuration.UseCases;

public sealed class SettingNotFoundException(string key) : ResourceNotFoundException($"Setting '{key}' not found.");

// "Every change": nothing about audit in the handler (AuditAllCommands and RecordChangesOf).
[RequirePermission<ManageConfiguration>]
public sealed record ChangeSetting(string Key, string Value) : Command;

public sealed class ChangeSettingHandler(ConfigDbContext db) : ICommandHandler<ChangeSetting>
{
    // Success: the change and the event ("Setting.modified", target "<key>", old/new value) commit together.
    // Denied (no permission) / failed / rolled back / uncertain commit: one failure record after the final outcome.
    public async Task<Either<Exception, Unit>> HandleAsync(ChangeSetting command, IMessageContext context, CancellationToken ct)
    {
        var setting = await db.Settings.FindAsync([command.Key], ct);
        if (setting is null)
            return new SettingNotFoundException(command.Key);
        setting.Value = command.Value;
        return unit;
    }
}

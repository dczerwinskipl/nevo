using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Configuration.Authorization;
using Shop.Configuration.Domain;
using Shop.Configuration.Persistence;

namespace Shop.Configuration.UseCases;

// "Selected operations": an explicit operation name and a business event.
[RequirePermission<ManageConfiguration>]
public sealed record RotateApiKey(string Client) : Command;

[Audited("configuration.rotate-api-key")]
public sealed class RotateApiKeyHandler(ConfigDbContext db, IAuditLog audit) : ICommandHandler<RotateApiKey>
{
    public Task<Either<Exception, Unit>> HandleAsync(RotateApiKey command, IMessageContext context, CancellationToken ct)
    {
        db.Settings.Add(new Setting { Key = $"api-key:{command.Client}", Value = Guid.NewGuid().ToString("N"), IsSecret = true });   // automatic event: values redacted
        audit.Record(new AuditEvent("api-key.rotated", Target: command.Client,
            Details: new Dictionary<string, string> { ["generation"] = "new" }));
        return UnitExt.DefaultEitherTask;
    }
}

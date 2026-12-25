using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework;

/// <summary>Marker options whose validation checks the outbox model at startup (<c>ValidateOnStart</c>).</summary>
internal sealed class EfOutboxDeliveryStartup;

internal sealed class EfOutboxDeliveryStartupValidator(IServiceScopeFactory scopeFactory) : IValidateOptions<EfOutboxDeliveryStartup>
{
    public ValidateOptionsResult Validate(string? name, EfOutboxDeliveryStartup options)
    {
        // A coordinator-enlisted context resolves a service which is IAsyncDisposable only. Reading the model opens no
        // connection, so disposal completes synchronously.
        var scope = scopeFactory.CreateAsyncScope();
        try
        {
            var context = scope.ServiceProvider.GetRequiredService<IOutboxDbContext>().ChangeTracker.Context;
            var key = context.Model.FindEntityType(typeof(OutboxMessage))?.FindPrimaryKey()?.Properties.Select(p => p.Name);

            return key is not null && key.ToHashSet().SetEquals([nameof(OutboxMessage.MessageId), nameof(OutboxMessage.Receiver)])
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(
                    $"The primary key of {nameof(OutboxMessage)} in the model of '{context.GetType().Name}' must be "
                    + $"{nameof(OutboxMessage.MessageId)} and {nameof(OutboxMessage.Receiver)}. Call ApplyOutboxConfiguration() "
                    + $"and remove an own HasKey for {nameof(OutboxMessage)}.");
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}

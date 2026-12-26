using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Outbox;

namespace NEvo.Messaging.EntityFramework;

/// <summary>Marker options whose validation checks the outbox model and the transports at startup (<c>ValidateOnStart</c>).</summary>
internal sealed class EfOutboxDeliveryStartup;

internal sealed class EfOutboxDeliveryStartupValidator(IServiceScopeFactory scopeFactory, IOptions<OutboxDeliveryOptions> deliveryOptions)
    : IValidateOptions<EfOutboxDeliveryStartup>
{
    public ValidateOptionsResult Validate(string? name, EfOutboxDeliveryStartup options)
    {
        var errors = new List<string>();

        // A coordinator-enlisted context resolves a service which is IAsyncDisposable only. Reading the model opens no
        // connection, so disposal completes synchronously.
        var scope = scopeFactory.CreateAsyncScope();
        try
        {
            var context = scope.ServiceProvider.GetRequiredService<IOutboxDbContext>().ChangeTracker.Context;
            var key = context.Model.FindEntityType(typeof(OutboxMessage))?.FindPrimaryKey()?.Properties.Select(p => p.Name);

            if (key is null || !key.ToHashSet().SetEquals([nameof(OutboxMessage.MessageId), nameof(OutboxMessage.Receiver)]))
            {
                errors.Add(
                    $"The primary key of {nameof(OutboxMessage)} in the model of '{context.GetType().Name}' must be "
                    + $"{nameof(OutboxMessage.MessageId)} and {nameof(OutboxMessage.Receiver)}. Call ApplyOutboxConfiguration() "
                    + $"and remove an own HasKey for {nameof(OutboxMessage)}.");
            }

            CheckTransports(scope.ServiceProvider, errors);
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private void CheckTransports(IServiceProvider serviceProvider, List<string> errors)
    {
        var transports = serviceProvider.GetServices<IOutboxTransport>().Select(t => t.Receiver).ToList();

        IReadOnlyDictionary<Type, string[]> routes;
        try
        {
            routes = deliveryOptions.Value.Routes;
        }
        catch (OptionsValidationException)
        {
            // The validation of the options reports it.
            return;
        }

        foreach (var (eventType, receivers) in routes)
        {
            foreach (var receiver in receivers.Except(transports, StringComparer.Ordinal))
            {
                errors.Add($"Event '{eventType.FullName}' is routed to the receiver '{receiver}', which has no {nameof(IOutboxTransport)}.");
            }
        }

        foreach (var duplicate in transports.GroupBy(name => name, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add($"The receiver '{duplicate.Key}' has more than one {nameof(IOutboxTransport)}.");
        }
    }
}

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Enables repeatable operations (<see cref="IRepeatableMessage"/>) at stage 350 of the message and handler pipelines.
    /// Pair with an <see cref="IOperationStore"/> (such as <c>AddEntityFrameworkOperations&lt;TDbContext&gt;()</c>) and
    /// <see cref="IOperationCaller"/> (provided by <c>AddMessageAuthorization()</c>).
    /// </summary>
    public static IServiceCollection AddOperations(this IServiceCollection services, Action<OperationOptions>? configure = null)
    {
        Check.Null(services);

        var options = services.AddOptions<OperationOptions>()
            .Validate(o => o.Retention > TimeSpan.Zero, "OperationOptions.Retention must be greater than zero.")
            .ValidateOnStart();

        if (configure is not null)
        {
            options.Configure(configure);
        }

        if (!services.Any(d => d.ServiceType == typeof(OperationsMarker)))
        {
            services.AddSingleton(new OperationsMarker());
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.AddMessageProcessingMiddleware<OperationMessageProcessingMiddleware>(MessageProcessingStage.Operation);
            services.AddMessageProcessingHandlerMiddleware<OperationHandlerMiddleware>(MessageProcessingHandlerStage.Operation);
        }

        return services;
    }
}

internal sealed class RepeatableMessageRegistrationValidation;

internal sealed class RepeatableMessageStartupValidator(
    IEnumerable<IMessageHandlerProvider> handlerProviders,
    OperationsMarker? operationsMarker = null) : IValidateOptions<RepeatableMessageRegistrationValidation>
{
    public ValidateOptionsResult Validate(string? name, RepeatableMessageRegistrationValidation options)
    {
        var errors = new List<string>();
        var repeatableHandlers = new Dictionary<Type, List<MessageHandlerDescription>>();

        foreach (var provider in handlerProviders)
        {
            foreach (var handler in provider.GetMessageHandlers().Values.SelectMany(h => h))
            {
                var description = handler.HandlerDescription;
                if (!typeof(IRepeatableMessage).IsAssignableFrom(description.MessageType))
                {
                    continue;
                }

                if (!repeatableHandlers.TryGetValue(description.MessageType, out var list))
                {
                    list = [];
                    repeatableHandlers[description.MessageType] = list;
                }

                list.Add(description);
            }
        }

        if (repeatableHandlers.Count == 0)
        {
            return ValidateOptionsResult.Success;
        }

        if (operationsMarker is null)
        {
            var missing = repeatableHandlers
                .SelectMany(kv => kv.Value.Select(d => $"'{d.MessageType.FullName}' (handler '{d.HandlerType.FullName}')"))
                .Distinct();
            errors.Add("Repeatable messages are registered without AddOperations(): " + string.Join(", ", missing) + ".");
        }

        foreach (var (messageType, handlers) in repeatableHandlers)
        {
            if (typeof(Event).IsAssignableFrom(messageType))
            {
                errors.Add($"Repeatable message '{messageType.FullName}' cannot derive from Event; IRepeatableMessage is only for single-handler messages.");
            }

            if (handlers.Count > 1)
            {
                errors.Add($"Repeatable message '{messageType.FullName}' has {handlers.Count} handlers; IRepeatableMessage requires exactly one handler.");
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }

        return ValidateOptionsResult.Success;
    }
}

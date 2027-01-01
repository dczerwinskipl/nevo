using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Core;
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
        if (operationsMarker is not null)
        {
            return ValidateOptionsResult.Success;
        }

        var missing = new List<string>();
        foreach (var provider in handlerProviders)
        {
            foreach (var handler in provider.GetMessageHandlers().Values.SelectMany(h => h))
            {
                var description = handler.HandlerDescription;
                if (typeof(IRepeatableMessage).IsAssignableFrom(description.MessageType))
                {
                    missing.Add($"'{description.MessageType.FullName}' (handler '{description.HandlerType.FullName}')");
                }
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "Repeatable messages are registered without AddOperations(): " + string.Join(", ", missing.Distinct()) + ".");
        }

        return ValidateOptionsResult.Success;
    }
}

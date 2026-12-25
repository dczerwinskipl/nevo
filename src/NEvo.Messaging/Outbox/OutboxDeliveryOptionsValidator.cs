using Microsoft.Extensions.Options;

namespace NEvo.Messaging.Outbox;

internal sealed class OutboxDeliveryOptionsValidator : IValidateOptions<OutboxDeliveryOptions>
{
    public ValidateOptionsResult Validate(string? name, OutboxDeliveryOptions options)
    {
        var errors = new List<string>();
        if (options.LeaseDuration <= TimeSpan.Zero)
        {
            errors.Add($"{nameof(OutboxDeliveryOptions)}.{nameof(OutboxDeliveryOptions.LeaseDuration)} must be positive.");
        }

        if (options.BatchSize <= 0)
        {
            errors.Add($"{nameof(OutboxDeliveryOptions)}.{nameof(OutboxDeliveryOptions.BatchSize)} must be positive.");
        }

        if (options.MaxAttempts <= 0)
        {
            errors.Add($"{nameof(OutboxDeliveryOptions)}.{nameof(OutboxDeliveryOptions.MaxAttempts)} must be positive.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

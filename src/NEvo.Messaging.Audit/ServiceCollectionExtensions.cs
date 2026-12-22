using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Audit.Extensibility;
using NEvo.Audit.Internal;
using NEvo.Core;
using NEvo.Messaging.Audit;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static class MessageAuditServiceCollectionExtensions
{
    /// <summary>
    /// Integrates audit into the handler pipeline: stage 150 allocates the operation entry, stage 460 opens its execution scope;
    /// the metadata enricher adds the message, correlation and causation ids. Audited handlers are those with
    /// <see cref="AuditedAttribute"/>, and with <see cref="MessageAuditOptions.AuditAllCommands"/> every command handler on a
    /// store with a log. Requires <c>AddTransactionalMessaging()</c>; startup validation (<c>ValidateOnStart</c>) rejects audited
    /// handlers that do not resolve to Required or RequiresNew.
    /// </summary>
    public static NevoAuditBuilder AddMessageAudit(this NevoAuditBuilder builder, Action<MessageAuditOptions>? configure = null)
    {
        Check.Null(builder);
        var services = builder.Services;
        var options = services.FirstOrDefault(d => d.ServiceType == typeof(MessageAuditOptions))?.ImplementationInstance as MessageAuditOptions;
        var first = options is null;
        if (options is null)
        {
            options = new MessageAuditOptions();
            services.AddSingleton(options);
        }

        configure?.Invoke(options);
        if (!first)
        {
            return builder;
        }

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuditMetadataEnricher, MessageAuditMetadataEnricher>());
        services.TryAddSingleton(sp => new AuditedHandlerSelector(
            sp.GetRequiredService<MessageAuditOptions>(),
            sp.GetService<TransactionPolicyResolver>(),
            sp.GetRequiredService<AuditStores>()));
        services.TryAddScoped(sp => new AuditEntryMiddleware(
            sp.GetRequiredService<AuditRuntime>(), sp.GetRequiredService<AuditedHandlerSelector>(), sp.GetRequiredService<IExecutionScopeAccessor>()));
        services.TryAddScoped(sp => new AuditExecutionMiddleware(sp.GetRequiredService<AuditRuntime>(), sp.GetRequiredService<IExecutionScopeAccessor>()));
        services.AddScoped(sp => new MessageProcessingHandlerMiddlewareConfig(
            sp.GetRequiredService<AuditEntryMiddleware>(), shouldApply: null, AuditEntryMiddleware.Order));
        services.AddScoped(sp =>
        {
            var selector = sp.GetRequiredService<AuditedHandlerSelector>();
            return new MessageProcessingHandlerMiddlewareConfig(
                sp.GetRequiredService<AuditExecutionMiddleware>(),
                input => selector.Select(
                    input.MessageHandler, input.Message, input.Context.ServiceProvider.GetService<ITransactionContext>()?.CurrentTransaction) is not null,
                AuditExecutionMiddleware.Order);
        });

        services.TryAddSingleton<IValidateOptions<MessageAuditStartup>>(sp => new MessageAuditValidator(
            sp.GetServices<IMessageHandlerProvider>(),
            sp.GetRequiredService<AuditedHandlerSelector>(),
            sp.GetService<TransactionalMessagingMarker>() is not null));
        services.AddOptions<MessageAuditStartup>().ValidateOnStart();
        return builder;
    }
}

internal sealed class MessageAuditStartup;

internal sealed class MessageAuditValidator(
    IEnumerable<IMessageHandlerProvider> providers, AuditedHandlerSelector selector, bool transactionalMessaging)
    : IValidateOptions<MessageAuditStartup>
{
    public ValidateOptionsResult Validate(string? name, MessageAuditStartup options)
    {
        var errors = new List<string>();
        var descriptions = providers
            .SelectMany(p => p.GetMessageHandlers().Values.SelectMany(h => h))
            .Select(h => h.HandlerDescription)
            .DistinctBy(d => (d.HandlerType, d.MessageType, d.Method))
            .ToList();

        foreach (var description in descriptions)
        {
            var attribute = AuditedHandlerSelector.AttributeOf(description);
            var isCommand = AuditedHandlerSelector.IsCommandHandler(description);
            if (attribute is null && !(selector.AuditsAllCommands && isCommand))
            {
                continue;
            }

            var handler = $"{description.HandlerType.Name} ({description.MessageType.Name})";
            if (!transactionalMessaging)
            {
                errors.Add($"Audited handler {handler} needs transactional messaging: call AddTransactionalMessaging().");
                continue;
            }

            if (selector.ResolveForStartup(description) is not { } resolved)
            {
                continue;
            }

            resolved.Match(
                policy =>
                {
                    var audited = attribute is not null || selector.Stores.Has(NEvo.Audit.Internal.AuditStores.Normalize(policy.StoreKey));
                    if (audited && policy.Propagation is not (TransactionPropagation.Required or TransactionPropagation.RequiresNew))
                    {
                        errors.Add(
                            $"Audited handler {handler} resolves to propagation {policy.Propagation}; an audited operation needs a transaction " +
                            "on its log's store: add [Transactional] (Required or RequiresNew).");
                    }
                },
                error => errors.Add($"Audited handler {handler}: its transaction policy cannot be resolved: {error.Message}"));
        }

        if (errors.Count > 0)
        {
            throw new AuditConfigurationException("The message audit configuration is rejected:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return ValidateOptionsResult.Success;
    }
}

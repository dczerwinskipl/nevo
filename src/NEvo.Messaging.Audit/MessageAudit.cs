using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.Extensibility;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Audit;

public sealed class MessageAuditOptions
{
    /// <summary>Every command handler whose transaction store has an audit log is an audited operation.</summary>
    public bool AuditAllCommands { get; set; }
}

/// <summary>The id of the message being handled, kept on its context for the metadata enricher.</summary>
public sealed class AuditMessageFeature
{
    public string? MessageId { get; set; }
}

/// <summary>Adds the message, correlation and causation ids from the message context.</summary>
internal sealed class MessageAuditMetadataEnricher(IMessageContextAccessor accessor) : IAuditMetadataEnricher
{
    public void Enrich(AuditMetadataBuilder metadata)
    {
        if (accessor.MessageContext is not { } context)
        {
            return;
        }

        metadata.MessageId = context.GetFeature<AuditMessageFeature>().MessageId;
        metadata.CorrelationId = context.CorrelationId.IfNoneUnsafe((string?)null);
        metadata.CausationId = context.CausationId.IfNoneUnsafe((string?)null);
    }
}

/// <summary>Which handlers are audited, under which operation name and on which store.</summary>
internal sealed class AuditedHandlerSelector(
    MessageAuditOptions options,
    TransactionPolicyResolver? resolver,
    NEvo.Audit.Internal.AuditStores stores)
{
    public static AuditedAttribute? AttributeOf(MessageHandlerDescription description)
        => description.Method?.GetCustomAttribute<AuditedAttribute>(false) ?? description.HandlerType.GetCustomAttribute<AuditedAttribute>(false);

    public static bool IsCommandHandler(MessageHandlerDescription description)
        => description.InterfaceType is { IsGenericType: true } handlerInterface
           && handlerInterface.GetGenericTypeDefinition().FullName is
               "NEvo.Messaging.Cqrs.Commands.ICommandHandler`1"
               or "NEvo.Messaging.Cqrs.Commands.ICommandHandler`2";

    public AuditedHandler? Select(IMessageHandler handler, IMessage message, ITransactionBoundary? active)
    {
        var description = handler.HandlerDescription;
        var attribute = AttributeOf(description);
        var isCommand = IsCommandHandler(description);
        if (attribute is null && !(options.AuditAllCommands && isCommand))
        {
            return null;
        }

        if (resolver is null)
        {
            return new AuditedHandler(attribute?.Operation ?? message.GetType().Name, string.Empty, attribute is not null);
        }

        var policy = ResolvePolicy(description, message, active);
        if (policy.IsLeft)
        {
            return null; // the transaction stage reports its own configuration or guarantee error; nothing was entered
        }

        var storeKey = NEvo.Audit.Internal.AuditStores.Normalize(policy.Match(p => p.StoreKey, _ => null));
        if (attribute is null && stores.Find(storeKey) is null)
        {
            return null; // AuditAllCommands skips commands whose store has no log.
        }

        return new AuditedHandler(attribute?.Operation ?? message.GetType().Name, storeKey, attribute is not null);
    }

    public bool TransactionalMessagingMissing => resolver is null;

    public Either<Exception, TransactionPolicy> ResolvePolicy(MessageHandlerDescription description, IMessage message, ITransactionBoundary? active)
        => message is Event @event
            ? resolver!.ResolveHandlerPolicy(description.HandlerType, EventExecutionMode.Sequential, description.Method, active)
            : resolver!.ResolveMessagePolicy(message, null, description.HandlerType, description.Method, active);

    /// <summary>Startup resolution of a handler's policy (no active transaction).</summary>
    public Either<Exception, TransactionPolicy>? ResolveForStartup(MessageHandlerDescription description)
    {
        var messageType = description.MessageType;
        if (resolver is null || messageType.IsAbstract || messageType.IsInterface || messageType.ContainsGenericParameters)
        {
            return null;
        }

        var message = (IMessage)RuntimeHelpers.GetUninitializedObject(messageType);
        return ResolvePolicy(description, message, null);
    }

    public AuditStoresView Stores => new(stores);

    public readonly struct AuditStoresView(NEvo.Audit.Internal.AuditStores stores)
    {
        public bool Has(string storeKey) => stores.Find(storeKey) is not null;
    }

    public bool AuditsAllCommands => options.AuditAllCommands;
}

internal sealed record AuditedHandler(string Operation, string StoreKey, bool Explicit);

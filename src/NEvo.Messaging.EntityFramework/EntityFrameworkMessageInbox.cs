using LanguageExt;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// EF Core inbox. When an EF transaction is active in the scope, the inbox context must be enlisted in it and
/// registrations are flushed immediately inside it, so a concurrent duplicate surfaces as
/// <see cref="DuplicateMessageProcessingException"/> and rolls back the duplicate business writes.
/// <para>
/// The inbox takes no part in a transaction on another connection when its context is registered for another store: nothing is
/// checked or written, so <b>such a message is not deduplicated</b>. The inbox row could not commit together with the changes.
/// </para>
/// </summary>
public sealed class EntityFrameworkMessageInbox(
    IInboxDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null) : IMessageInbox
{
    private readonly IInboxDbContext _dbContext = Check.Null(dbContext);

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        Check.Null(message);
        var messageId = message.Id;
        return QueryAsync(ct => _dbContext.InboxProcessedMessages.AnyAsync(ipm => ipm.MessageId == messageId, ct), cancellationToken);
    }

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        Check.Null(handler);
        Check.Null(message);
        var messageId = message.Id;
        var handlerKey = handler.HandlerDescription.Key;
        return QueryAsync(ct => _dbContext.InboxProcessedHandlers.AnyAsync(ipm => ipm.MessageId == messageId && ipm.HandlerKey == handlerKey, ct), cancellationToken);
    }

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        Check.Null(message);
        return RegisterAsync(new InboxProcessedMessage(message.Id, DateTime.UtcNow), message.Id, null, cancellationToken);
    }

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        Check.Null(handler);
        Check.Null(message);
        var handlerKey = handler.HandlerDescription.Key;
        return RegisterAsync(new InboxProcessedHandler(message.Id, handlerKey, DateTime.UtcNow), message.Id, handlerKey, cancellationToken);
    }

    private Task<Either<Exception, bool>> QueryAsync(Func<CancellationToken, Task<bool>> query, CancellationToken cancellationToken) =>
        ParticipateAsync(
            async transaction =>
            {
                try
                {
                    return Either<Exception, bool>.Right(await query(cancellationToken));
                }
                catch (Exception ex)
                {
                    return EfTransactionParticipation.Fail(transaction, ex);
                }
            },
            outside: false);

    private Task<Either<Exception, Unit>> RegisterAsync<TEntry>(TEntry row, Guid messageId, string? handlerKey, CancellationToken cancellationToken)
        where TEntry : class =>
        ParticipateAsync(transaction => RegisterAsync(row, messageId, handlerKey, transaction, cancellationToken), outside: Unit.Default);

    /// <summary>Runs <paramref name="action"/> in the active transaction, if any; <paramref name="outside"/> is the answer when the inbox takes no part in it.</summary>
    private Task<Either<Exception, T>> ParticipateAsync<T>(Func<IEfTransaction?, Task<Either<Exception, T>>> action, T outside) =>
        EfTransactionParticipation.IsOutside(transactionCoordinator, _dbContext)
            .Match(
                Right: isOutside => isOutside
                    ? Task.FromResult(Either<Exception, T>.Right(outside))
                    : EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext)
                        .Match(
                            Right: transaction => action(transaction.ToNullable()),
                            Left: ex => Task.FromResult(Either<Exception, T>.Left(ex))),
                Left: ex => Task.FromResult(Either<Exception, T>.Left(ex)));

    private async Task<Either<Exception, Unit>> RegisterAsync<TEntry>(
        TEntry row, Guid messageId, string? handlerKey, IEfTransaction? transaction, CancellationToken cancellationToken)
        where TEntry : class
    {
        EntityEntry<TEntry>? entry = null;
        try
        {
            // Pending (business) changes are flushed first, so a failure of the inbox flush below can only come from the inbox row.
            if (_dbContext.ChangeTracker.HasChanges())
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            entry = _dbContext.Add(row);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }
        catch (DbUpdateException ex) when (entry is not null && ex.Entries.Any(e => ReferenceEquals(e.Entity, row)))
        {
            entry.State = EntityState.Detached;
            var duplicate = new DuplicateMessageProcessingException(
                messageId,
                handlerKey,
                handlerKey is null
                    ? $"Message '{messageId}' was already registered as processed by a concurrent delivery."
                    : $"Message '{messageId}' was already registered as processed by handler '{handlerKey}' in a concurrent delivery.",
                ex);
            transaction?.MarkRollbackOnly(duplicate);
            return duplicate;
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }
}

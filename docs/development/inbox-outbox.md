---
id: development.inbox-outbox
type: architecture
title: Inbox and outbox
status: current
read_when:
  - working with inbox or outbox
  - implementing idempotency
  - modifying message persistence
summary: >
  Inbox (idempotency) and outbox (transactional message publishing) abstractions,
  and the delivery of outbox events: contracts, lease and order. Both are opt-in — not required for basic messaging scenarios.
related:
  - development.transaction-model
  - development.messaging-pipeline
---

# Inbox and outbox

This is the maintainer-level document for the inbox/outbox mechanism internals — the
consumer-facing "how do I enable this in my own handler" guide lives at
`docs/usage/inbox-outbox.md`.

## Subsystem responsibility

Both patterns are **opt-in**. Not every message handler requires idempotency or transactional
publishing. A service that can tolerate duplicate processing or has no outgoing messages
does not need either.

## Registration

`AddInbox()` installs message and handler middleware inside the corresponding
transaction stages. `AddOutbox()` selects `OutboxMessagePublishStrategy` as the
default external strategy. Register storage separately with
`AddEntityFrameworkInbox<TDbContext>()` and `AddEntityFrameworkOutbox<TDbContext>()`.
`AddEntityFrameworkOutboxDelivery<TDbContext>()` replaces `AddOutbox()` and the last call; see
[Outbox delivery](#outbox-delivery).
See the [consumer guide](../usage/inbox-outbox.md) for registration and migrations.

Domain events never reach either store. Their in-process envelope skips the inbox at both levels, and the envelope
mapper refuses to put it into an outbox row. An outbox route for a domain event stops the start of a host with
`NEvo.Messaging.Ddd`. What goes to other hosts is the integration event of a
[mapping or mapper](../reference/packages/NEvo.Messaging.Ddd.md#what-an-aggregate-announces), stored in the transaction of
the command like any other event. See [the in-process message](messaging-pipeline.md#the-in-process-message).

## Persistence contracts

Forward the caller's `CancellationToken` and propagate `Left` before processing
the result. The handler overloads use `handler.HandlerDescription.Key`.

```csharp
public interface IMessageInbox
{
    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default);
}

public interface IMessageOutbox
{
    Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int count, int? partition = null, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, CancellationToken cancellationToken = default);
}
```

## Inbox policy and redelivery

**`InboxOptions.EnableHandlerLevel = false` by default.** A sequential `RequiresNew`
handler can commit before a sibling fails. If the event rolls back, redelivery runs
that successful handler again. Set `EnableHandlerLevel = true` to record its success
in its independent transaction and skip it on redelivery.

- `EnableMessageLevel = true` checks `MessageId` for commands and sequential events.
  Success registers the message after processing. Result messages (`IMessage<TResult>`,
  including queries) bypass the inbox.
- `ParallelEventMode = ParallelEventInboxMode.HandlerLevelOnly` skips the message
  check and tracks each handler by `(MessageId, HandlerKey)` even when
  `EnableHandlerLevel` is false. Redelivery skips recorded successes and retries
  missing handlers. Use `RequiresNew` for atomic per-handler writes. The default
  `Suppress` gives only best-effort deduplication. `Disabled` bypasses both checks.
- `RequireTransaction = true` enforces middleware ordering when transactions are
  registered. It allows non-transactional processing and does not open a transaction.

### What the inbox guarantees

1. **Detection.** A committed key makes the check succeed as a duplicate. Middleware
   skips the work and returns success.
2. **Execution.** Two concurrent deliveries can both pass the check and run the handler.
3. **Commit.** EF flushes the inbox key immediately inside the enlisted transaction.
   A competing insert for the same key can return `Left(DuplicateMessageProcessingException)`.
   The losing transaction rolls back its business changes and outbox rows.
4. **External effects.** HTTP calls and direct broker sends can happen twice.
   Use downstream idempotency keys or stage delivery in the outbox.

### The inbox and a transaction on another connection

`EntityFrameworkMessageInbox` looks at the active EF transaction of the scope. The connection comes first, because it alone
decides whether the inbox row and the changes can commit together:

| # | Active EF transaction and inbox context | Result |
|---|---|---|
| 1 | No EF transaction is active | The inbox checks and saves on its own |
| 2 | The context uses the same `DbConnection` object as the transaction, whatever store it is registered for | It joins and deduplicates |
| 3 | Another connection, and the context is registered for **another store** than the transaction | It takes no part: nothing is checked or written |
| 4 | Another connection, and the context is registered for the store of the transaction, or for none | `TransactionGuaranteeException`, and the transaction rolls back |

**A message in row 3 is not deduplicated:** a second delivery runs its handler again. Deduplication needs the inbox row and
the changes in one transaction, and two connections cannot give that. In row 3 `IsAlreadyProcessedAsync` answers `false`,
`RegisterProcessedAsync` writes nothing (it does not flush pending changes of the inbox context either), and the transaction
is not marked rollback-only. It applies to the message level and the handler level.

Row 4 is a configuration mistake and must not switch deduplication off silently. The store of a context is the one it was
registered for with the EF transaction builder. Only NEvo's own coordinator knows it (an internal member, not part of
`IEfTransactionCoordinator`), so with another implementation of the interface row 3 is rejected like row 4.

The **outbox** has no row 3. A context that cannot join is always rejected, because leaving out an outgoing message would
lose it.

### Saving and reading envelopes

`SaveMessageAsync` stages the row in an active enlisted EF transaction. The next
flush (including a nested dispatch checkpoint or the pre-commit checkpoint) writes
it alongside business changes. Only commit makes it durable. Outside a transaction
EF saves immediately. A persistence failure marks an active transaction rollback-only.

EF serializes the string header dictionary as JSON using `System.Text.Json`.
`GetMessagesToPublishAsync` restores `MessageContextHeaders` with the message ID,
type, payload and partition key. Blank legacy headers become empty headers.
Malformed JSON fails the batch with `Left`. Reads select `Created` rows without a
receiver by `Order` (set by the application when the row is created), then
`MessageId`, optionally filtering by partition. `SaveMessageAsync` writes partition
zero and an empty receiver; for those rows the application supplies the publisher and coordinates its readers.

A row that the database refuses outside a transaction stays tracked in the `DbContext` of the scope, so later saves in
that scope fail too. This holds for both stores.

## Outbox delivery

`AddEntityFrameworkOutboxDelivery<TDbContext>()` adds the publish strategy (`OutboxDeliveryPublishStrategy`), the store and a
hosted service. The [consumer guide](../usage/inbox-outbox.md#deliver-events-to-other-hosts) has the registration.

### Contracts

`IOutboxDeliveryStore` is the storage side and `IOutboxTransport` the way to one receiver, both in `NEvo.Messaging.Outbox`.
The store is separate from `IMessageOutbox`, so an implementation of that interface does not change. Signatures and the meaning
of each result are in the [package reference](../reference/packages/NEvo.Messaging.md#outbox-delivery-storage-nevomessagingoutbox).

### One row per receiver

Publishing stores one row per receiver in the transaction of the business change, with the primary key `MessageId` and
`Receiver`. Each row has its own status, counters, lease and next attempt, so one receiver's failure does not touch
another's. The rows are stored before the local handlers run; if storing fails, no handler runs and the transaction is
rollback-only.

### Lease

The worker runs one loop per transport. `LeaseAsync` takes a row with a conditional update that succeeds only if the row is
still free and unchanged, so several instances can run. Every later change of the row requires the same `LeaseId`; a
`Right(false)` means that somebody else has changed it. A call is cancelled when its lease ends, and a later row of a batch is
sent only while half of its lease is left. When the outcome of a send cannot be recorded, the row is sent again:
**delivery is at least once**.

Rows are leased one by one. When a later one fails, `LeaseAsync` returns `Left`, and the rows already taken wait until their
lease ends.

### Order and its limits

`OrderKey` reads the `[PartitionKey]` property into the column `PartitionKey`. A row with a key can be taken only if it is the
first undelivered (waiting or set aside) row of its key and receiver and no other row of them is leased. The order is
`Order`, then `MessageId`; `Order` is set by the application when the row object is created.

It is therefore the order of publishing, not of commits:

- Changes of one object have to exclude each other (a row version, for example), or a later change can be published first.
- Between instances it is only as exact as their UTC clocks.
- Clocks that differ by more than the lease let one worker take rows that another still sends.

The column `Partition` is a different thing and stays zero; see [failure semantics](failure-semantics.md#outbox-partition-assignment-semantics).

### Why a bad event does not stop the others

- A failure delays only its own row, and through the order only its key. Rows without a key never wait for each other.
- Takeable rows are ordered by their number of deferrals first, so events that keep being deferred do not fill the batch
  ahead of healthy ones.
- Only an answer with `Reached` = false can pause the receiver, and only after three **different** events got one without a
  success between them. One bad event alone never does.
- A row with unreadable headers is set aside and the others are taken.
- A counted failure ends after `MaxAttempts` in a set aside row, which an operator retries or discards.

## Wire format

`MessageEnvelopeDto` carries the serialized message, type name, and context headers.
`IMessageTypeMapper` maps between `Type` and string name. The default implementation
(`DefaultMessageTypeMapper`) uses the full type name with assembly.

## When to use

| Scenario | Inbox | Outbox |
|---|---|---|
| External message from another service | Yes — prevent duplicate processing | Yes — publish response atomically |
| Internal in-process command | No — not needed | No — no external transport |
| Fire-and-forget event with no state | No | No |
| Event with independently committed handlers | Enable handler records | Stage external sends per transaction |

## Inbox vs repeatable operations

The inbox does **not** remember user operations. Use [Repeatable operations](../usage/repeatable-operations.md)
(`AddOperations()`) when a client may repeat an HTTP write command after a lost response:

| Aspect | Inbox (`AddInbox()`) | Repeatable operations (`AddOperations()`) |
|---|---|---|
| Purpose | Deduplicate at-least-once transport redeliveries | At-most-once execution for user-retried write commands |
| Key | `MessageId` (and `HandlerKey` at handler level) | `(Principal.ToKey(), OperationId)` (UUIDv7) |
| Payload comparison | None | SHA-256 fingerprint (`operation.reused` on mismatch) |
| Result-bearing messages (`IMessage<TResult>`) | Skipped | Supported; serialized JSON result replayed unchanged |
| Refusals | Not stored | Final refusals (`MessageRefusedException`, `OutdatedVersionException`) stored post-rollback and replayed |
| Expiry | None | Enforced from UUIDv7 timestamp (`operation.expired`) + hourly bounded cleanup |
| Wrong store / missing shared transaction | Skipped for another store | Fails with `TransactionGuaranteeException` |

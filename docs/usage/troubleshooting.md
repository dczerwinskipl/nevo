---
id: guides.troubleshooting
type: product
title: Troubleshooting
status: current
summary: >
  Common failure patterns when working with NEvo, generalized beyond any single
  example app, cross-linking the relevant known-issues entries.
read_when:
  - diagnosing common NEvo runtime, DI, or messaging errors
---

# Troubleshooting

## Goal

Recognize common NEvo failure patterns and know where to look, without having to
rediscover each one from source.

## Prerequisites

None — this is a reference for diagnosing problems in a service you've already built
following the other usage guides.

## Steps

This guide is organized by symptom, not as a sequential walkthrough.

### A request always fails with a generic error, even with a seemingly-valid token

Over `NEvo.Messaging.Web` a permission denial or a missing identity is `403`, an absent or
invisible resource is `404`, a refusal of a handler and a concurrency conflict are `409`, and everything else, including an
unavailable access provider and a validation failure, is `500`. An event at `/dispatch` is always `500` (see the
[status mapping](../reference/packages/NEvo.Messaging.Web.md#inbound-headers-and-status-mapping)). For a `500`, read the problem `detail` and the logs.

For a `403` or a `404` you did not expect, check the grant and its scope (see
[Authorization](authorization.md)): a role assigned without a scope grants nothing on a scoped
permission, and a row outside the scope looks like a missing one. A `403` on `/iam` outside
Development usually means the session has no MFA
([IAM security and deployment](iam-security-and-deployment.md)).

### A call to another service fails

The type of the `Left` says what happened (see
[how the caller reads an answer](../reference/packages/NEvo.Messaging.Web.md#how-the-caller-reads-an-answer)). For
`MessageReceiverUnavailableException`, read the `InnerException`:

- `Reached` = false: check the address, that the receiver maps its endpoints at it, that it does not answer with a redirect, and
  the token. A token that cannot be obtained is an `HttpRequestException` without a status, with the answer of the token endpoint
  inside.
- `Reached` = true: the receiver or something in front of it was too slow or could not finish. Read its logs; it may have
  handled the message.

For an `HttpResponseException`, read `StatusCode` and `Body`.

### A request fails with 409, or a client stopped repeating a failed request

`409` with `nevoCode: concurrency-conflict` means that somebody else changed the same data first.
Read the current state and send the request again. It does not always mean that nothing was stored;
see [Events](events.md#concurrency-conflicts). A conflict used to be `500`: a client or resilience
handler that repeats every 5xx no longer repeats it.

A conflict that still answers `500` is one of these: an event received at `/dispatch`; several
failed handlers of one event; an EF Core exception that a handler wrapped in its own exception; or a
host that uses EF Core without `AddEntityFrameworkMessageTransactions`.

### An operation reports success but the data is gone or was never persisted

If you're using `NEvo.Ddd.EventSourcing` without registering your own `IEventStreamStore`,
this is expected after a restart or in another process: the default store is in memory. See
[the default event store is not durable](../project/known-issues.md#the-default-event-store-is-not-durable).

More generally: a `Right`/success result confirms your handler's own logic ran, not
that every downstream persistence call actually wrote data — check the specific
persistence mechanism (event store, outbox, orchestration-state repository) for its
own known gaps in `docs/project/known-issues.md` before assuming success means
persisted.

### Cross-service dispatch doesn't seem to reach the other service

Verify you're checking the **receiving** service's side effects, not the caller's — see
[Cross-service messaging](cross-service-messaging.md) § Verification. A successful
dispatch from the caller's perspective (a `Right` result) only confirms the HTTP call
succeeded, not that the receiving handler's own logic completed as expected.

### An OAuth/token grant type you expect to work returns "unsupported grant type"

Confirm your identity provider actually implements the grant type you're requesting —
declaring a grant type as "allowed" in server configuration (e.g. OpenIddict's
`AllowClientCredentialsFlow()`) does not guarantee every endpoint handler actually
checks for and handles it.

### Orchestration state doesn't survive a restart, or `CompleteAsync` throws

No `IOrchestratorStateRepository` implementation exists anywhere in this repository
today — see `docs/project/known-issues.md` § "No orchestration-state persistence
implementation exists". This is not a configuration mistake; it requires writing your
own implementation.

### Transaction fails or work runs twice

- For `TransactionConfigurationException`, check that `AddTransactionalMessaging()`
  has a provider such as `AddEntityFrameworkMessageTransactions<AppDbContext>()`.
  Use `AddInbox()` to place checks inside transaction middleware.
- For `TransactionGuaranteeException`, check the store key and physical connection
  across contexts. Parallel handlers cannot join a shared transaction.
- For `TransactionAbortedException`, inspect the first nested failure. Returning
  `Right` cannot clear a rollback-only transaction.
- For `TransactionCommitOutcomeUncertainException`, reconcile durable state by
  message ID before retrying. The database may already have committed.
- If a sequential `RequiresNew` handler repeats, enable `EnableHandlerLevel`.
  If polling fails, inspect the returned `Left` for malformed JSON and check that
  the [headers migration](inbox-outbox.md) was applied.

## Constraints and failure modes

This guide covers patterns confirmed across the framework's current known gaps — it is
not exhaustive. For a defect not listed here, check
`docs/project/known-issues.md` directly, and the specific package's own doc's
"Limitations" section.

## Verification

Not applicable — this is a reference guide, not a walkthrough with its own outcome.

## Next steps

`docs/project/known-issues.md` — the full list of confirmed defects and gaps this
guide draws from.

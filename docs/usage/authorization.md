---
id: guides.authorization
type: product
title: Authorization
status: current
summary: >
  Configuring [AllowPermission] end-to-end given there is no DI registration helper
  spanning the whole chain, and what to expect when a check fails.
read_when:
  - configuring authorization and permissions in NEvo
  - using [AllowPermission] on commands, queries, or HTTP endpoints
---

# Authorization

## Goal

Enforce a permission check on a command handler, end-to-end: from ASP.NET Core claims,
through `NEvo.Authorization`'s provider abstractions, to `[AllowPermission]` on your
handler method.

## Prerequisites

- [`NEvo.Authorization`](../reference/packages/NEvo.Authorization.md),
  [`NEvo.Web.Authorization`](../reference/packages/NEvo.Web.Authorization.md), and
  [`NEvo.Messaging.Authorization`](../reference/packages/NEvo.Messaging.Authorization.md)
  all referenced.
- A command handler already working (see [Commands](commands.md)).

## Steps

### 1. Register claims-based authorization

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddClaimsAuthorization<Guid, User<Guid>, DefaultClaimUserProvider<Guid>, MyDataScope>();
```

`MyDataScope` is your own `AuthDataScope` subtype carrying whatever scoping data your
permissions need (e.g. a tenant or company ID).

### 2. Register the messaging-pipeline middleware — manually

**No single DI helper wires all three packages together.** Register both pieces of
`NEvo.Messaging.Authorization` yourself, in the right stage:

```csharp
builder.Services.AddMessageProcessingMiddleware<UserContextMiddleware<Guid, User<Guid>, MyDataScope>>(
    MessageProcessingStage.Authorization);
builder.Services.AddMessageProcessingHandlerMiddleware<ValidatePermissionMiddleware<Guid, User<Guid>>>(
    MessageProcessingHandlerStage.Authorization);
```

The stage constants in `NEvo.Messaging.Handling` place authorization outside
the transaction and inbox of each respective chain regardless of registration
order. `UserContextMiddleware` loads permissions before message retry, transaction
and inbox. `ValidatePermissionMiddleware` checks each handler before its handler
transaction and inbox. The enclosing message transaction may already be active
at that point, and a message inbox hit can skip the handler chain entirely.

### 3. Define a permission mapper

```csharp
public class OrderPermissionMapper : IPermissionMapper<MyDataScope>
{
    public bool CanMapRole(Role<MyDataScope> role) => role.Name == "OrderManager";
    public IEnumerable<IPermission> MapRole(Role<MyDataScope> role)
        => [new Permission<MyDataScope>("orders:create", role.DataScope)];
}

builder.Services.AddSingleton<IPermissionMapper<MyDataScope>, OrderPermissionMapper>();
```

### 4. Annotate your handler and write a validator

```csharp
public class CreateOrderHandler : ICommandHandler<CreateOrder>
{
    [AllowPermission("orders:create", typeof(OrderScopeValidator))]
    public Task<Either<Exception, Unit>> HandleAsync(CreateOrder message, IMessageContext context, CancellationToken cancellationToken)
        => UnitExt.DefaultEitherTask;
}

public class OrderScopeValidator : IDataScopeMessageValidator<MyDataScope, CreateOrder>
{
    // Called once per user permission named "orders:create" of type Permission<MyDataScope>.
    // Return true to grant access for that permission.
    public bool Validate(MyDataScope dataScope, CreateOrder message) => true;
}
```

A user permission is considered only when its name equals `PermissionName` (ordinal
comparison) — `"orders:create"` above; access is granted when any such permission also
validates successfully against your validator. A user holding a differently named
permission is denied even if its data scope would validate.

The user, roles and permissions come only from the registered providers; a `user-context`
message header is ignored.

## Constraints and failure modes

- **A permission-denied failure currently surfaces as a generic HTTP `500`, not
  `403`**, when exposed via `NEvo.Messaging.Web`'s default endpoint mapping — see
  `docs/project/known-issues.md` § "Authorization surfaces a generic HTTP 500, not
  403". If your API needs a real `403`, you need your own result-handling layer that
  inspects the exception before it reaches the default mapping.
- `AllowPermissionAttribute`'s constructor-time check that `validatorType` implements
  the required interface is disabled — an incorrect `validatorType` surfaces only at
  first invocation, not at startup. See `docs/project/known-issues.md`.
- `AddClaimsAuthorization` does not register `IHttpContextAccessor` — you must call
  `AddHttpContextAccessor()` yourself, or DI resolution fails at first use.

## IAM management (`NEvo.Iam`)

**Management access needs MFA.** Outside Development, a user gets the IAM management permissions (`iam.*` of NEvo) only
when the request's claims contain `amr` = `mfa`. A session or token obtained with the password alone never gets them,
also when the account receives them later. Business permissions are not affected, and neither are service clients and
`system` jobs. When you build a host:

- select embedded IAM with `UseNevoIam()`; local roles or a custom access provider cannot grant these permissions
  (startup fails);
- with an external identity provider, make it send `amr` with `mfa`, or map its claim where you validate the token;
- a job or test that names only a user id has no management access.

The exact rule for delegated and merged identities is in
[`NEvo.Iam`](../reference/packages/NEvo.Iam.md#management-access-needs-mfa).

**Trusted redirect URIs are a required production setting** (`NEvo.Iam.Identity`). List every client's complete redirect
and post-logout URI in `Iam:Identity:TrustedRedirectUris` before you register or use the client. Outside Development an
empty list trusts nothing, so only client credentials work. See
[Trusted redirect destinations](../reference/packages/NEvo.Iam.Identity.md#trusted-redirect-destinations).

**Recovering a lost second factor** (`NEvo.Iam.Identity`): the administrator runs `ResetAccountMfa`; then, only when the
password is lost or exposed, `ResetAccountPassword`, and the user sets a new one; then `IssueMfaEnrollmentCode`, and hands
the returned code over a separate channel. The user signs in with the password, enters the code, enrolls and signs in
again. The order matters; see
[Recovering a lost second factor](../reference/packages/NEvo.Iam.Identity.md#recovering-a-lost-second-factor).

When the application manages roles and access with [`NEvo.Iam`](../reference/packages/NEvo.Iam.md), an operation that
changes a role's permissions or assignments (`AssignRole`, `UpdateRolePermissions`, `ApplyRoleTemplateProposal`) can
return `Left(IamConcurrencyConflictException)`: another operation changed the same role after this one read it. Nothing
was saved, and NEvo does not retry it.

To repeat it, send the command again in a new DI scope, under the actor's identity. Over HTTP the failure is a `500`, so
the client sends the request again. The repeated command is authorized and validated against the current state and can
now be denied, so do not treat the conflict as a success that is merely delayed. A bounded loop is in
[`NEvo.Iam`](../reference/packages/NEvo.Iam.md), "Management commands and queries".

**Starting several hosts together.** Hosts of one application may start at the same moment, on a new database and when a
new version adds a permission or changes a template. The IAM startup synchronization repeats itself, at most 5 attempts in
total, only after a recognized conflict with another host; every host starts, and no restart or staggered rollout is
needed. Each lost attempt leaves one `Failed` audit record of `iam.catalog.sync` or `iam.role-templates.provision`
(`database-error`, or `concurrency-conflict` for a catalog update). They are expected and need no action. Migrations must
still be complete before any host starts. Details: [`NEvo.Iam`](../reference/packages/NEvo.Iam.md), "Startup sync".

**Upgrading the administrator role.** When a new module adds IAM management permissions to `iam-administrator`, an
existing database only gets a pending proposal. To apply it:

1. Take the version from the startup Warning ("... has a pending upgrade to version ...") or from the audit record
   `iam.role-template.proposal-created`.
2. Set `Iam:SystemRoleUpgrade` to that version and restart.
3. Check for the audit record `iam.system-role.upgraded`.

**Every current holder of `iam-administrator` gets the new permissions.** Assignments and revocations stay as they are. The
approval is for that one version and is spent once applied; it also applies a proposal that was dismissed. Without it
nothing is granted, and an administrator still cannot apply the proposal by command (anti-escalation). Details:
[`NEvo.Iam`](../reference/packages/NEvo.Iam.md), "Upgrading the system role".

## Verification

A request with a user holding the required permission succeeds (your handler runs); a
request with a user lacking it returns the generic `500` described above (not silent
success) — confirming the check is actually being enforced, even though the status
code doesn't distinguish it from other failures.

## Next steps

[Troubleshooting](troubleshooting.md) — for diagnosing failures once authorization is
wired up.

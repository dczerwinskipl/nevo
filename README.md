<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/brand/nevo-dotnet-repository-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/brand/nevo-dotnet-repository-light.svg">
    <img alt="nevo dotNET" src="./assets/brand/nevo-dotnet-repository-light.svg" width="320">
  </picture>
</p>

<p align="center"><strong>Modular .NET building blocks for services that grow over time.</strong></p>

<p align="center">
  Build with ASP.NET Core and Entity Framework Core. Compose messaging, transactions, authorization, auditing and identity management as your application evolves. Adopt what you need, without committing to a full-stack framework.
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#start-small-compose-as-you-grow">Architecture</a> ·
  <a href="#extensible-messaging--execution">Messaging</a> ·
  <a href="#transactions--reliability">Transactions</a> ·
  <a href="#authorization">Authorization</a> ·
  <a href="#iam">IAM</a> ·
  <a href="#auditing">Auditing</a> ·
  <a href="#packages">Packages</a>
</p>

**At a glance**

- **Composable architecture:** adopt individual capabilities without replacing your existing application stack.
- **Extensible message execution:** an open messaging foundation with built-in commands, queries, and events, plus extension points for custom execution models.
- **Transactional consistency:** coordinated persistence, inbox and outbox.
- **Fine-grained authorization:** typed permissions, scoped grants and resource-level access.
- **Composable IAM:** permission catalog, role management and access assignments.
- **Execution-aware auditing:** operation outcomes and entity changes.

> **Project status:** NEvo targets `net10.0` and is in active pre-release development. NuGet packages are not published yet — clone the repository and reference the `src/` projects you need via `ProjectReference` (see [Installation](docs/usage/installation.md)). Experimental modules (`NEvo.Ddd.EventSourcing`, `NEvo.Orchestrating`) are marked in the package catalog.

---

## Design principles

- **Explicit configuration over hidden conventions:** handlers, pipelines, transaction boundaries, and audit rules are wired visibly in DI.
- **Composable capabilities over mandatory architecture:** adopt individual capabilities without introducing unnecessary dependencies.
- **Extensible foundations over closed abstractions:** built-in patterns such as CQRS and events sit on the same `IMessageHandlerFactory` and `IMessageProcessingStrategy` contracts you can use for your own execution models.
- **Typed contracts and explicit execution outcomes:** operations return `Either<Exception, T>` rather than relying on exceptions for expected business failures.
- **Consistent execution semantics across messaging and direct services:** the same transaction, authorization, and audit rules apply whether code runs inside a message handler or directly via `ITransactionalExecutor` / `IAuditedExecutor`.
- **Built on standard .NET abstractions:** integrates with ASP.NET Core Minimal APIs, `Microsoft.Extensions.DependencyInjection`, `Options`, and Entity Framework Core.

---

## Start small. Compose as you grow.

Keep complexity in check on day one. Every capability is independent, so you can start with a simple ASP.NET Core web service using authorization and auditing, evolve into a modular monolith with messaging, CQRS, transaction boundaries, and IAM, split into microservices with outbox and bounded contexts, or scale to an enterprise system with multi-tenancy and advanced patterns — without committing to a fixed order.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/start-small-compose-as-you-grow-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/start-small-compose-as-you-grow-light.svg">
    <img alt="Start small. Compose as you grow: modular incremental adoption path" src="./assets/readme/start-small-compose-as-you-grow-light.svg" width="820">
  </picture>
</p>

---

## Quick start

Expose your first business operation over HTTP:

```csharp
using System.Collections.Concurrent;
using LanguageExt;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<InvoiceStore>();
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddScoped<CreateInvoiceHandler>();
builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
    o.Handlers.Add(typeof(CreateInvoiceHandler)));

var app = builder.Build();
app.MapCommandEndpoint<CreateInvoice>("/api/invoices");
app.Run();

public sealed record CreateInvoice(string Number, decimal Amount) : Command;

public sealed class InvoiceStore
{
    public ConcurrentBag<CreateInvoice> Invoices { get; } = [];
}

public sealed class CreateInvoiceHandler(InvoiceStore store) : ICommandHandler<CreateInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(
        CreateInvoice command, IMessageContext context, CancellationToken ct)
    {
        store.Invoices.Add(command);
        return UnitExt.DefaultEitherTask;
    }
}
```

Create your first invoice:

```bash
curl -i -X POST http://localhost:5000/api/invoices \
  -H "Content-Type: application/json" \
  -d '{"number":"INV-001","amount":1250.00}'
```

For `ProjectReference` setup and EF Core-backed handlers, see [Installation](docs/usage/installation.md), [Quick start](docs/usage/quick-start.md), and the applications under [`examples/`](#examples--documentation).

---

## Extensible messaging & execution

`NEvo.Messaging` is an extensible message execution foundation, not a CQRS-only library. Commands and queries (`NEvo.Messaging.Cqrs`) and events (`NEvo.Messaging`) are built-in concepts, not an exhaustive list of supported execution models.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/unified-execution-pipeline-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/unified-execution-pipeline-light.svg">
    <img alt="A unified execution pipeline: built-in concepts and consumer extensions" src="./assets/readme/unified-execution-pipeline-light.svg" width="820">
  </picture>
</p>

By implementing `IMessage`, `IMessageHandlerFactory`, and `IMessageProcessingStrategy` (or `IMessageProcessingStrategyWithResult`), you can build your own execution abstractions on top of `NEvo.Messaging` — such as queue-based message consumers, scheduled jobs and background workers, workflow activities, or application-specific handler contracts. Those custom concepts reuse the same `IMessageContext`, handler resolution, middleware pipelines (`MessageProcessingStage` and `MessageProcessingHandlerStage`), correlation/causation tracking, transaction management, authorization, and auditing when configured.

For example, a consumer can define `IJob` and `IJobHandler<TJob>` contracts and write handlers in the exact same style as commands or queries:

```csharp
public interface IJob : IMessage;

public interface IJobHandler<in TJob> where TJob : IJob
{
    Task<Either<Exception, Unit>> ExecuteAsync(TJob job, IMessageContext context, CancellationToken ct);
}

public sealed record GenerateMonthlyInvoices(Guid CompanyId, DateOnly Month) : IJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime CreatedAt { get; } = DateTime.UtcNow;
}

public sealed class GenerateMonthlyInvoicesHandler : IJobHandler<GenerateMonthlyInvoices>
{
    public Task<Either<Exception, Unit>> ExecuteAsync(
        GenerateMonthlyInvoices job, IMessageContext context, CancellationToken ct)
        => UnitExt.DefaultEitherTask;
}
```

<details>
  <summary>Adapter wiring (<code>IMessageHandlerFactory</code>)</summary>

```csharp
public sealed class JobHandlerAdapterFactory(ILogger<MessageHandlerAdapter> logger) : IMessageHandlerFactory
{
    public Type ForInterface => typeof(IJobHandler<>);

    public IMessageHandler Create(MessageHandlerDescription description)
        => new MessageHandlerAdapter(description, logger);

    public IEnumerable<MessageHandlerDescription> GetMessageHandlerDescriptions(Type handlerType, Type handlerInterface)
    {
        yield return new MessageHandlerDescription(
            Key: $"{handlerType.FullName}-{handlerInterface.GetGenericArguments()[0]}",
            HandlerType: handlerType,
            MessageType: handlerInterface.GetGenericArguments()[0],
            InterfaceType: handlerInterface,
            ReturnType: typeof(Unit),
            Method: InterfaceMethodResolver.Resolve(handlerType, handlerInterface, nameof(IJobHandler<IJob>.ExecuteAsync)));
    }
}
```

</details>

Middleware stages are optional, and you can plug custom middleware into any stage of either pipeline via `AddMessageProcessingMiddleware<T>` and `AddMessageProcessingHandlerMiddleware<T>`.

See [Commands](docs/usage/commands.md), [Queries](docs/usage/queries.md), and [Events](docs/usage/events.md).

---

## Transactions & reliability

`NEvo.Transactions` drives both message handlers and direct application code (`ITransactionalExecutor`) through a single coordinator. When configured on the same store boundary, business data, outbox messages, and success audit records commit or roll back together.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/one-transaction-model-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/one-transaction-model-light.svg">
    <img alt="One transaction model: shared transaction boundary for messaging and direct execution" src="./assets/readme/one-transaction-model-light.svg" width="820">
  </picture>
</p>

Direct execution works without `NEvo.Messaging` using the same propagation policies (`Required`, `RequiresNew`, `Supports`, `Suppress`) and retry rules:

```csharp
public sealed class InvoiceService(ITransactionalExecutor transactions, ShopDbContext db)
{
    public Task<Either<Exception, Guid>> CreateAsync(
        Guid companyId, string number, decimal amount, CancellationToken ct) =>
        transactions.ExecuteAsync(_ =>
        {
            var invoice = Invoice.Create(companyId, number, amount);
            db.Invoices.Add(invoice);
            return Task.FromResult<Either<Exception, Guid>>(invoice.Id);
        }, ct);
}
```

To add idempotent inbox deduplication and transactional outbox storage for `ShopDbContext`, wire `NEvo.Messaging.EntityFramework` (see [Inbox/outbox](docs/usage/inbox-outbox.md)).

---

## Authorization

`NEvo.Authorization` works independently of `NEvo.Iam`: you can define typed permissions, resolve grants from local roles (`UseLocalRoles`) or your own `IAccessProvider`, and enforce access in HTTP endpoints, message handlers, or direct services.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/authorize-operations-and-data-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/authorize-operations-and-data-light.svg">
    <img alt="Authorize operations and data: scoped access enforcement and EF Core query filtering" src="./assets/readme/authorize-operations-and-data-light.svg" width="820">
  </picture>
</p>

Authorization follows three steps:

1. **Define** — declare a typed permission with scope dimensions (`Permission.Define(...)`).
2. **Enforce** — protect the operation (`[RequirePermission<ReadInvoices>]`).
3. **Filter** — restrict queries and bulk updates to authorized rows (`authorizer.For<ReadInvoices>().Query(...)`). `NEvo.Authorization.EntityFramework` translates grants into server-side `WHERE` predicates and protects scope-defining properties when performing authorized bulk updates.

```csharp
public static class InvoiceScopes
{
    public static readonly ScopeDimension<Guid> Company = new("company");
}

public sealed class ReadInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.read", "Read invoices")
            .InGroup("invoices")
            .ScopedBy(InvoiceScopes.Company);
}

[RequirePermission<ReadInvoices>]
public sealed record GetInvoices(int Skip, int Take) : Query<InvoicePage>;

public sealed class GetInvoicesHandler(IAuthorizer authorizer, ShopDbContext db)
    : IQueryHandler<GetInvoices, InvoicePage>
{
    public Task<Either<Exception, InvoicePage>> HandleAsync(
        GetInvoices query, IMessageContext context, CancellationToken ct)
    {
        var visible = authorizer.For<ReadInvoices>().Query(db.Invoices);

        return visible
            .OrderBy(i => i.Number)
            .Skip(query.Skip).Take(query.Take)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .ToListAsync(ct)
            .BindAsync(items => visible.CountAsync(ct)
                .MapAsync(total => new InvoicePage(items, total)));
    }
}
```

See [Authorization](docs/usage/authorization.md) and [`NEvo.Authorization.EntityFramework`](docs/reference/packages/NEvo.Authorization.EntityFramework.md).

---

## IAM

When an application outgrows static role configuration, `NEvo.Iam` plugs into `NEvo.Authorization` (`AddNevoAuthorization(a => a.UseNevoIam())`) without changing your domain handlers:

- **Permission catalog:** exposes registered `IPermissionDefinition` metadata and groups for management UIs.
- **Roles & templates:** creates, updates, and assigns scoped roles in a dedicated IAM module.
- **Anti-escalation:** prevents callers from granting permissions or scopes they do not hold themselves.
- **Bootstrap & recovery:** seeds initial administrator access via configuration and supports controlled recovery when admin access is lost.
- **Audited by default:** every IAM write runs through `NEvo.Audit` and rejects un-audited or raw-SQL mutations.

> **Scope note:** `NEvo.Iam` currently covers permission catalogs, role management, access assignments, and bootstrap/recovery. User directory, password/passkey credentials, and OAuth/OIDC token issuance remain outside `NEvo.Iam` (see `examples/BookingSystem/NEvo.Booking.Identity.Api` for a separate OpenIddict host).

See [`NEvo.Iam`](docs/reference/packages/NEvo.Iam.md).

---

## Auditing

`NEvo.Audit` and `NEvo.Audit.EntityFramework` record audited operations and entity changes, both via `AddMessageAudit(...)` for command handlers and directly via `IAuditedExecutor` outside messaging. Under a shared transaction boundary, **succeeded operations** commit atomically with the business changes they audited; **failed and denied operations** are recorded separately so their audit trail survives a rollback. Unaudited writes to protected data are rejected before any SQL executes.

```csharp
builder.Services.AddNevoAudit(audit => audit
    .Configure(o => o.ApplicationContext = "config-tool")
    .AddEntityFrameworkLog<ConfigDbContext>(log => log
        .RecordChangesOf<Setting>(c => c
            .IncludeValues()
            .RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Key)))
        .RecordChangesOf<FeatureFlag>()
        .RequireAuditedOperation())
    .AddMessageAudit(o => o.AuditAllCommands = true));
```

### See auditing in action

When an application imports configuration settings, NEvo records the operation and the affected data. Regular values remain visible in the audit trail, while sensitive values are automatically redacted according to your configured rules.

For example, importing a UI theme and a database password produces the following audit records:

| Field | `ui.theme` record | `db.password` record |
| --- | --- | --- |
| `Operation` | `configuration.import` | `configuration.import` |
| `Outcome` | `AuditOutcome.Succeeded` | `AuditOutcome.Succeeded` |
| `Target` | `ui.theme` | `db.password` |
| `Details` | contains `"dark"` | `"hunter2"` redacted before persistence |
| `CorrelationId` / `MessageId` | populated from ambient / message metadata | populated from ambient / message metadata |

See [Audit](docs/usage/audit.md) and [`NEvo.Audit`](docs/reference/packages/NEvo.Audit.md).

---

## Packages

All 24 packages live under `src/` and target `net10.0`. See [Package classification](docs/reference/packages/classification.md) and [Package boundaries](docs/development/package-boundaries.md).

<details>
  <summary><strong>Core &amp; Transactions</strong> (2 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Core`](src/NEvo.Core) | Middleware pipeline primitives, functional types (`Either`, `Option`), and shared abstractions. Zero internal NEvo dependencies. | [Docs](docs/reference/packages/NEvo.Core.md) |
| [`NEvo.Transactions`](src/NEvo.Transactions) | Transaction policy model, `ITransactionalExecutor`, and the single transaction engine shared by direct execution and messaging. | [Docs](docs/reference/packages/NEvo.Transactions.md) |

</details>

<details>
  <summary><strong>Messaging &amp; CQRS</strong> (6 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Messaging`](src/NEvo.Messaging) | Message processing pipeline, `IMessageContext`, events (`AddEvents()`), handler registry, and inbox/outbox abstractions. | [Docs](docs/reference/packages/NEvo.Messaging.md) |
| [`NEvo.Messaging.Cqrs`](src/NEvo.Messaging.Cqrs) | Commands and queries (`AddCommands()`, `AddQueries()`) on top of `NEvo.Messaging`. | [Docs](docs/reference/packages/NEvo.Messaging.Cqrs.md) |
| [`NEvo.Messaging.Web`](src/NEvo.Messaging.Web) | HTTP endpoint mapping (`MapCommandEndpoint`, `MapQueryEndpoint`) and REST dispatch. | [Docs](docs/reference/packages/NEvo.Messaging.Web.md) |
| [`NEvo.Messaging.EntityFramework`](src/NEvo.Messaging.EntityFramework) | EF Core persistence for the transactional inbox and outbox. | [Docs](docs/reference/packages/NEvo.Messaging.EntityFramework.md) |
| [`NEvo.Messaging.Authorization`](src/NEvo.Messaging.Authorization) | Permission enforcement middleware in the message processing pipeline. | [Docs](docs/reference/packages/NEvo.Messaging.Authorization.md) |
| [`NEvo.Messaging.Audit`](src/NEvo.Messaging.Audit) | Wraps `[Audited]` command handlers (or all commands) in audited operations with correlation and causation metadata. | [Docs](docs/reference/packages/NEvo.Messaging.Audit.md) |

</details>

<details>
  <summary><strong>Authorization &amp; IAM</strong> (6 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Authorization`](src/NEvo.Authorization) | Transport-agnostic identity, scoped permission definitions, grant normalization, local roles, and access snapshot frames. | [Docs](docs/reference/packages/NEvo.Authorization.md) |
| [`NEvo.Authorization.EntityFramework`](src/NEvo.Authorization.EntityFramework) | Server-side EF Core query executor and static disjointness proofs for `ExecuteUpdateAsync`. | [Docs](docs/reference/packages/NEvo.Authorization.EntityFramework.md) |
| [`NEvo.Web.Authorization`](src/NEvo.Web.Authorization) | Claims adapter bridging ASP.NET Core `ClaimsPrincipal` identities into `NEvo.Authorization`. | [Docs](docs/reference/packages/NEvo.Web.Authorization.md) |
| [`NEvo.Iam`](src/NEvo.Iam) | Composable IAM module: `IamDbContext` persistence boundary, permission catalog, role templates, management commands/queries, and bootstrap/recovery. | [Docs](docs/reference/packages/NEvo.Iam.md) |
| [`NEvo.Iam.Web`](src/NEvo.Iam.Web) | HTTP endpoints of IAM management. | [Docs](docs/reference/packages/NEvo.Iam.Web.md) |
| [`NEvo.Iam.Identity`](src/NEvo.Iam.Identity) | Sign-in with ASP.NET Core Identity and OpenIddict, MFA and the login pages. | [Docs](docs/reference/packages/NEvo.Iam.Identity.md) |

</details>

<details>
  <summary><strong>Audit, Persistence &amp; Web</strong> (4 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Audit`](src/NEvo.Audit) | Storage-agnostic audit runtime: `IAuditedExecutor`, `IAuditLog`, outcome classification, failure writer, redaction, and `nevo-audit` health check. | [Docs](docs/reference/packages/NEvo.Audit.md) |
| [`NEvo.Audit.EntityFramework`](src/NEvo.Audit.EntityFramework) | Append-only `AuditRecord` store, automatic entity change capture, and execution-time write admission interceptors. | [Docs](docs/reference/packages/NEvo.Audit.EntityFramework.md) |
| [`NEvo.EntityFramework`](src/NEvo.EntityFramework) | Shared EF Core infrastructure, `EfTransactionProvider`, migrations, and commit-ownership checks. | [Docs](docs/reference/packages/NEvo.EntityFramework.md) |
| [`NEvo.Web`](src/NEvo.Web) | HTTP client wrapper with pluggable authentication strategies and a REST client base. | [Docs](docs/reference/packages/NEvo.Web.md) |

</details>

<details>
  <summary><strong>Domain-driven design</strong> (3 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Ddd`](src/NEvo.Ddd) | Aggregate roots that collect domain events, typed ids and refusals. No dependencies at all. | [Docs](docs/reference/packages/NEvo.Ddd.md) |
| [`NEvo.Messaging.Ddd`](src/NEvo.Messaging.Ddd) | Domain event handlers in the transaction of the command, and mappings from domain events to integration events. | [Docs](docs/reference/packages/NEvo.Messaging.Ddd.md) |
| [`NEvo.Ddd.EntityFramework`](src/NEvo.Ddd.EntityFramework) | Fails a commit that would lose domain events, and stores typed ids as plain values. | [Docs](docs/reference/packages/NEvo.Ddd.EntityFramework.md) |

</details>

<details>
  <summary><strong>Experimental</strong> (3 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Ddd.EventSourcing`](src/NEvo.Ddd.EventSourcing) | Experimental event-sourced aggregates with decidable command handling, on the domain events and mappings of the DDD packages (the default store is in-memory). | [Docs](docs/reference/packages/NEvo.Ddd.EventSourcing.md) |
| [`NEvo.Orchestrating`](src/NEvo.Orchestrating) | Experimental process orchestration and saga coordination. Depends only on `NEvo.Core`. | [Docs](docs/reference/packages/NEvo.Orchestrating.md) |
| [`NEvo.Orchestrating.EntityFramework`](src/NEvo.Orchestrating.EntityFramework) | EF Core entity configuration for orchestration state (schema/mapping only; no repository implementation yet). | [Docs](docs/reference/packages/NEvo.Orchestrating.EntityFramework.md) |

</details>

---

## Roadmap

- **Available today:** `NEvo.Core`, `NEvo.Messaging` (+ CQRS, Web, Entity Framework), `NEvo.Transactions`, `NEvo.Authorization` (+ Entity Framework, Web), `NEvo.Iam` (permission catalog, roles, assignments, anti-escalation, bootstrap/recovery), `NEvo.Ddd` (+ Messaging, Entity Framework), and `NEvo.Audit` (+ Entity Framework, Messaging).
- **Planned:** Architectural archetype presets and fluent capability builders (such as `AddNevoModularMonolith` or `AddNevoMicroservice`) to reduce DI boilerplate, simplified handler registration, Identity module extensions (users, OAuth/OIDC integration), and NuGet distribution. Confirmed gaps are in [Known issues](docs/project/known-issues.md).
- **Experimental:** `NEvo.Ddd.EventSourcing`, `NEvo.Orchestrating`, `NEvo.Orchestrating.EntityFramework`.

---

## Examples & documentation

- [`examples/BookingSystem`](examples/BookingSystem/README.md): a hotel booking system whose modules run as a monolith or as microservices. See the [walkthrough](docs/usage/example-app-walkthrough.md).
- [`examples/EventSourcing`](examples/EventSourcing): a standalone Documents service on the experimental `NEvo.Ddd.EventSourcing`. See its [walkthrough](examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/WALKTHROUGH.md).
- [`examples/IamConsole`](examples/IamConsole): an IAM identity host with its login pages, the admin console and a mailbox, run in Docker.
- [`examples/Concepts/NEvo.Examples.Concepts`](examples/Concepts/NEvo.Examples.Concepts/README.md): independent concepts that no application shows on its own, such as direct transactional execution, audit of a configuration tool and the ways to announce integration events.
- [Documentation hub](docs/README.md) · [Usage guides](docs/usage/README.md) · [Maintainer docs](docs/development/README.md) · [Known issues](docs/project/known-issues.md)

Build and run the test suite locally:

```bash
git clone https://github.com/dczerwinskipl/nevo.git
cd nevo
dotnet build
dotnet test
```

---

## Working with AI

NEvo is built by a solo maintainer working alongside AI coding agents (Claude Code, Codex, and Antigravity) using **[Nevo SpecFlow](https://github.com/dczerwinskipl/nevo-specflow)** (`nevo-specflow`) for specifications, architectural design, task breakdowns, and independent reviews.

- **Agent instructions:** [`AGENTS.md`](AGENTS.md) and [`.nevo/agent-instructions.md`](.nevo/agent-instructions.md)
- **Docs CLI:** `nevo-specflow docs find|get|search|check`
- **Local workbench:** `nevo-specflow start` (port `4319`)

---

## See also

- **[Nevo SpecFlow](https://github.com/dczerwinskipl/nevo-specflow)** — spec-driven workbench and workflow engine used to develop NEvo.
- **Nevo UI** *(planned standalone package)* — React design system and UI components (currently incubated inside [Nevo SpecFlow](https://github.com/dczerwinskipl/nevo-specflow)).

---

## License

[Apache-2.0](LICENSE).

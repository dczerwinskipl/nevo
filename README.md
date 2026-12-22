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
  <a href="#modular-architecture">Architecture</a> ·
  <a href="#messaging--cqrs">Messaging</a> ·
  <a href="#transactions--reliability">Transactions</a> ·
  <a href="#authorization--iam">Authorization</a> ·
  <a href="#auditing">Auditing</a> ·
  <a href="#packages">Packages</a>
</p>

---

## Introduction

**NEvo** (.NET Evolution) is a set of independent `.NET 10` libraries for building business services on top of ASP.NET Core and Entity Framework Core.

Most frameworks ask you to buy into a full stack up front. NEvo takes the opposite approach: start with a minimal HTTP service or a single command pipeline, then layer in transactional outbox, scoped authorization, identity management, or execution-time auditing as your domain grows, without rewriting existing handlers.

> **Project status:** NEvo is in active pre-release development targeting `net10.0`. Packages are not published to NuGet yet — clone the repository and reference the `src/` projects you need via `ProjectReference` (see [Installation](docs/usage/installation.md)). Experimental modules (`NEvo.Ddd.EventSourcing`, `NEvo.Orchestrating`) are marked accordingly.

---

## Quick start

This minimal ASP.NET Core app registers the messaging pipeline, handles a `CreateInvoice` command, and exposes it over HTTP:

```csharp
using LanguageExt;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMessages();
builder.Services.AddCommands();

var app = builder.Build();
app.MapCommandEndpoint<CreateInvoice>("/api/invoices");
app.Run();

public sealed record CreateInvoice(Guid CompanyId, string Number, decimal Amount) : Command;

public sealed class CreateInvoiceHandler(ShopDbContext db) : ICommandHandler<CreateInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(
        CreateInvoice command,
        IMessageContext context,
        CancellationToken ct)
    {
        db.Invoices.Add(Invoice.Create(command.CompanyId, command.Number, command.Amount));
        return UnitExt.DefaultEitherTask;
    }
}
```

`AddCommands()` discovers `ICommandHandler<T>` implementations automatically, and `MapCommandEndpoint<CreateInvoice>` maps `POST /api/invoices` straight to `ICommandDispatcher`.

For prerequisites and `ProjectReference` setup, see [Installation](docs/usage/installation.md) and [Quick start](docs/usage/quick-start.md).

---

## Modular architecture

Every package builds on `NEvo.Core`, which has zero internal NEvo dependencies. You only wire the capabilities a service actually uses.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/compose-what-you-need-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/compose-what-you-need-light.svg">
    <img alt="Compose what you need: modular NEvo architecture" src="./assets/readme/compose-what-you-need-light.svg" width="820">
  </picture>
</p>

---

## Messaging & CQRS

`NEvo.Messaging` provides an extensible message pipeline with correlation, causation, and handler discovery. `NEvo.Messaging.Cqrs` adds commands, queries, and events on top of that pipeline.

```csharp
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddEvents();
```

Reading invoices follows the same handler pattern as creating them:

```csharp
public sealed record GetInvoices(int Skip, int Take) : Query<InvoicePage>;

public sealed class GetInvoicesHandler(ShopDbContext db) : IQueryHandler<GetInvoices, InvoicePage>
{
    public async Task<Either<Exception, InvoicePage>> HandleAsync(
        GetInvoices query,
        IMessageContext context,
        CancellationToken ct)
    {
        var items = await db.Invoices
            .OrderBy(i => i.Number)
            .Skip(query.Skip)
            .Take(query.Take)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .ToListAsync(ct);

        var total = await db.Invoices.CountAsync(ct);
        return new InvoicePage(items, total);
    }
}
```

See [Commands](docs/usage/commands.md), [Queries](docs/usage/queries.md), and [Events](docs/usage/events.md).

---

## Transactions & reliability

`NEvo.Transactions` provides a single transaction engine shared by message handlers and direct application services (`ITransactionalExecutor`). When configured against the same store boundary, business data, outbox messages, and success audit records commit or roll back together.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/one-transaction-model-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/one-transaction-model-light.svg">
    <img alt="One transaction model: shared transaction boundary for messaging and direct execution" src="./assets/readme/one-transaction-model-light.svg" width="820">
  </picture>
</p>

Wire EF Core transactions, messaging, and inbox/outbox deduplication for `ShopDbContext`:

```csharp
builder.Services.AddEntityFrameworkTransactions<ShopDbContext>();
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<ShopDbContext>();
builder.Services.AddInbox(o => o.EnableHandlerLevel = true);
builder.Services.AddEntityFrameworkInbox<ShopDbContext>();
builder.Services.AddEntityFrameworkOutbox<ShopDbContext>();
builder.Services.AddOutbox();
```

Outside message handlers, `ITransactionalExecutor` uses the same propagation (`Required`, `RequiresNew`, `Supports`, `Suppress`) and retry rules:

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

See [Inbox/outbox](docs/usage/inbox-outbox.md) and [`NEvo.Transactions`](docs/reference/packages/NEvo.Transactions.md).

---

## Authorization & IAM

Authorization in NEvo covers both operation entry (`[RequirePermission<T>]`) and resource-level data access (`IAuthorizer`). Instead of checking roles manually in every query, `NEvo.Authorization.EntityFramework` translates permission grants into server-side `WHERE` predicates and verifies that bulk updates cannot modify scope-bearing columns.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/readme/authorize-operations-and-data-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="./assets/readme/authorize-operations-and-data-light.svg">
    <img alt="Authorize operations and data: scoped access enforcement and EF Core query filtering" src="./assets/readme/authorize-operations-and-data-light.svg" width="820">
  </picture>
</p>

Define a scoped permission and enforce it directly in the invoice query:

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

When you need managed roles, assignments, and anti-escalation rules instead of local role configuration, `NEvo.Iam` adds a self-contained `IamDbContext` boundary, management commands and queries, and bootstrap/recovery workflows.

See [Authorization](docs/usage/authorization.md), [`NEvo.Authorization.EntityFramework`](docs/reference/packages/NEvo.Authorization.EntityFramework.md), and [`NEvo.Iam`](docs/reference/packages/NEvo.Iam.md).

---

## Auditing

`NEvo.Audit` and `NEvo.Audit.EntityFramework` record audited operations and entity changes inside the same database transaction, classify outcomes consistently (including denied and failed attempts), redact sensitive values, and block un-audited writes on protected `DbContext`s before any SQL executes.

```csharp
builder.Services.AddNevoAudit(audit => audit
    .Configure(o => o.ApplicationContext = "invoicing")
    .AddEntityFrameworkLog<ShopDbContext>(log => log
        .RecordChangesOf<Invoice>(c => c
            .IncludeValues()
            .RedactValuesWhen(i => AuditRedaction.IsSensitiveName(i.Number)))
        .RequireAuditedOperation())
    .AddMessageAudit(o => o.AuditAllCommands = true));
```

See [Audit](docs/usage/audit.md) and [`NEvo.Audit`](docs/reference/packages/NEvo.Audit.md).

---

## Packages

All packages live under `src/` and target `net10.0`. See [Package classification](docs/reference/packages/classification.md) and [Package boundaries](docs/development/package-boundaries.md).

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
| [`NEvo.Messaging`](src/NEvo.Messaging) | Message processing pipeline, `IMessageContext`, handler registry, and inbox/outbox abstractions. | [Docs](docs/reference/packages/NEvo.Messaging.md) |
| [`NEvo.Messaging.Cqrs`](src/NEvo.Messaging.Cqrs) | Commands, queries, events, and handler registration on top of `NEvo.Messaging`. | [Docs](docs/reference/packages/NEvo.Messaging.Cqrs.md) |
| [`NEvo.Messaging.Web`](src/NEvo.Messaging.Web) | HTTP endpoint mapping (`MapCommandEndpoint`, `MapQueryEndpoint`) and REST dispatch. | [Docs](docs/reference/packages/NEvo.Messaging.Web.md) |
| [`NEvo.Messaging.EntityFramework`](src/NEvo.Messaging.EntityFramework) | EF Core persistence for the transactional inbox and outbox. | [Docs](docs/reference/packages/NEvo.Messaging.EntityFramework.md) |
| [`NEvo.Messaging.Authorization`](src/NEvo.Messaging.Authorization) | Permission enforcement middleware in the message processing pipeline. | [Docs](docs/reference/packages/NEvo.Messaging.Authorization.md) |
| [`NEvo.Messaging.Audit`](src/NEvo.Messaging.Audit) | Wraps `[Audited]` command handlers (or all commands) in audited operations with correlation and causation metadata. | [Docs](docs/reference/packages/NEvo.Messaging.Audit.md) |

</details>

<details>
  <summary><strong>Authorization &amp; IAM</strong> (4 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Authorization`](src/NEvo.Authorization) | Transport-agnostic identity, scoped permission definitions, grant normalization, local roles, and access snapshot frames. | [Docs](docs/reference/packages/NEvo.Authorization.md) |
| [`NEvo.Authorization.EntityFramework`](src/NEvo.Authorization.EntityFramework) | Server-side EF Core query executor and static disjointness proofs for `ExecuteUpdateAsync`. | [Docs](docs/reference/packages/NEvo.Authorization.EntityFramework.md) |
| [`NEvo.Web.Authorization`](src/NEvo.Web.Authorization) | Claims adapter bridging ASP.NET Core `ClaimsPrincipal` identities into `NEvo.Authorization`. | [Docs](docs/reference/packages/NEvo.Web.Authorization.md) |
| [`NEvo.Iam`](src/NEvo.Iam) | Composable IAM module: `IamDbContext` persistence boundary, permission catalog, role templates, management commands/queries, and bootstrap/recovery. | [Docs](docs/reference/packages/NEvo.Iam.md) |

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
  <summary><strong>Experimental</strong> (3 packages)</summary>

| Package | Responsibility | Reference |
| --- | --- | --- |
| [`NEvo.Ddd.EventSourcing`](src/NEvo.Ddd.EventSourcing) | Experimental event-sourced aggregates, decidable command handling, and sequential event processing. | [Docs](docs/reference/packages/NEvo.Ddd.EventSourcing.md) |
| [`NEvo.Orchestrating`](src/NEvo.Orchestrating) | Experimental process orchestration and saga coordination. Depends only on `NEvo.Core`. | [Docs](docs/reference/packages/NEvo.Orchestrating.md) |
| [`NEvo.Orchestrating.EntityFramework`](src/NEvo.Orchestrating.EntityFramework) | EF Core entity configuration for orchestration state (schema/mapping only; no repository implementation yet). | [Docs](docs/reference/packages/NEvo.Orchestrating.EntityFramework.md) |

</details>

---

## Examples & documentation

- [`samples/NEvo.Documentation.Samples`](samples/NEvo.Documentation.Samples): Compiled, test-verified code samples for the Invoicing domain, direct transactions, scoped authorization, and auditing.
- [`examples/ExampleApp`](examples/ExampleApp): A 5-project .NET Aspire solution (`Identity.Api`, `ServiceA.Api`, `ServiceB.Api`, `Orchestration.AppHost`, `Orchestration.ServiceDefaults`) demonstrating OAuth token issuance, permission-checked commands, event publishing, and cross-service dispatch (also exercises experimental `NEvo.Ddd.EventSourcing`). See the [ExampleApp walkthrough](docs/usage/example-app-walkthrough.md).
- [Documentation hub](docs/README.md) · [Usage guides](docs/usage/README.md) · [Maintainer docs](docs/development/README.md) · [Known issues](docs/project/known-issues.md)

Build and run the full test suite locally:

```bash
git clone https://github.com/dczerwinskipl/nevo.git
cd nevo
dotnet build
dotnet test
```

---

## Working with AI

Specification, planning, review, and documentation discovery in this repository are driven externally by **Nevo SpecFlow** (`nevo-specflow`), keeping the .NET codebase decoupled from AI tooling.

- **Agent instructions:** [`AGENTS.md`](AGENTS.md) and [`.nevo/agent-instructions.md`](.nevo/agent-instructions.md)
- **Docs CLI:** `nevo-specflow docs find|get|search|check`
- **Local workbench:** `nevo-specflow start` (port `4319`)

---

## License

[Apache-2.0](LICENSE).

# ServiceA.Api walkthrough: the Invoice reference module

`ServiceA.Api` is the level 1–2 reference module for NEvo authorization. An accountant may
read invoices of companies A and B, create and update in A, approve in B (up to an approval
limit of 10 000) and delete nothing. The handlers (`Invoicing/InvoiceCommands.cs`,
`Invoicing/InvoiceQueries.cs`) use only the common path — `authorizer.For<P>().Query(...)`,
`EnsureAsync`, `Option` terminals with `RequireSome` — and are identical under both
compositions below. Only `Invoicing/InvoicingServiceCollectionExtensions.cs` differs by mode.

| Concept | Where |
|---|---|
| Permissions, company scope, bindings, approval-limit condition | `Invoicing/InvoicePermissions.cs` |
| Message-level `[RequirePermission<T>]` and handler checks | `Invoicing/InvoiceCommands.cs`, `Invoicing/InvoiceQueries.cs` |
| Absent and invisible invoice give one `404` | `InvoiceNotFoundException`, `RequireSome` |
| JWT validation and the two modes | `Invoicing/InvoicingServiceCollectionExtensions.cs` |
| Endpoints | `Routes.cs` |

Company ids used below: A = `00000000-0000-0000-0000-00000000000a`, B = `...0b`, C = `...0c`.

## Trusted claims source

Both modes use the same JWT bearer scheme, validated by the host. In Development the issuer
is the host's own `dotnet user-jwts` signing key (user secrets); tokens carry `sub` and plain
`role` claims. Outside Development the host must configure an external trusted issuer
(`Authentication:Schemes:Bearer:Authority` and `ValidAudiences`) whose tokens carry the claims
the mode reads, and it refuses to start if a development signing key is present. Roles are
trusted **only** because the host validated the issuer's signature: headers and request data
never supply roles. The legacy `Identity.Api` issuer is not used.

## Prerequisites

1. **SQL Server.** The host stores invoices (and the inbox/outbox) in SQL Server and applies its migrations at startup. Provide the
   connection string as `ConnectionStrings__ServiceASql`, for example with a local container:

   ```bash
   docker run -d --name servicea-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<Your_strong_password1>' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
   export ConnectionStrings__ServiceASql='Server=localhost,1433;Database=ServiceASql;User Id=sa;Password=<Your_strong_password1>;TrustServerCertificate=True'
   ```

   (Through the Aspire AppHost the connection string is injected; the AppHost starts ServiceA in `local-roles`. Change
   `Authorization__Mode` in `NEvo.ExampleApp.Orchestration.AppHost/Program.cs` for `claims-roles`.)
2. **Create the token before you start the host.** The project has a `UserSecretsId`; the first `dotnet user-jwts create` writes the
   signing key to user secrets, which a host that is already running has not loaded. If you create the first token while the host
   runs, **restart** it.

The mode is one configuration key, `Authorization:Mode`. Each launch profile sets it
(`Properties/launchSettings.json`); without it the host does not start.

## Mode `claims-roles`

Roles come from validated `role` claims (`LocalRoles.AssignFromScopedClaim("role")`). One claim
value carries one role and **that role's own scope**:
`roleId;dimension=v1,v2;permission.id:dimension=v1` — the second kind of segment narrows one
permission inside the scope; `*` is the explicit "unrestricted". Independent claims are never
crossed: a `company` claim next to a bare `role` claim gives the role no scope, and a bare role
grants nothing on a scoped permission.

```bash
cd examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api
dotnet user-jwts create --name anna \
  --role "accountant;company=00000000-0000-0000-0000-00000000000a,00000000-0000-0000-0000-00000000000b;invoices.create:company=00000000-0000-0000-0000-00000000000a;invoices.update:company=00000000-0000-0000-0000-00000000000a;invoices.approve:company=00000000-0000-0000-0000-00000000000b" \
  -o token
dotnet run --launch-profile claims-roles
```

## Mode `local-roles`

Roles are assigned to the token's `sub` from configuration (`Authorization:LocalRoles` in
`appsettings.Development.json`, bound with `LocalRoles.BindConfiguration`). Only `sub` (and
`principal_kind`, if present) is read; **role claims are ignored**.

```bash
dotnet user-jwts create --name anna -o token    # `anna` is assigned `accountant` in configuration
dotnet run --launch-profile local-roles
```

## Calls

```bash
TOKEN=<token printed above>
# list: only companies A and B, paging and total over the same authorized rows
curl -H "Authorization: Bearer $TOKEN" "http://localhost:7205/api/invoices?skip=0&take=20"
# read by id: 200 when visible; 404 when absent OR invisible (company C): no existence leak
curl -H "Authorization: Bearer $TOKEN" http://localhost:7205/api/invoices/<id>
# create in A: 200; in B or C: 403 before the handler runs
curl -X POST -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"companyId":"00000000-0000-0000-0000-00000000000a","number":"A-100","amount":10}' http://localhost:7205/api/invoices
# move (update with a destination): 403 when the destination company is not updatable
curl -X POST ... -d '{"invoiceId":"<id>","newCompanyId":"<company>"}' http://localhost:7205/api/invoices/move
# approve: 404 when the invoice is outside the approve scope or above the approval limit
curl -X POST ... -d '{"invoiceId":"<id>"}' http://localhost:7205/api/invoices/approve
# delete: not granted -> 403
curl -X POST ... -d '{"invoiceId":"<id>"}' http://localhost:7205/api/invoices/delete
```

No token, an unsigned token or a token signed by another key gives `401`. A valid token without
a grant gives `403`.

## Tests

`tests/NEvo.ExampleApp.Tests` starts this host with `WebApplicationFactory<Program>` and the same
configuration key and values the launch profiles set, on SQLite. Tokens are signed with a test key
configured the way `user-jwts` configures the host, so real JWT validation runs. The same scenario
runs in both modes (`InvoiceScenarioTests`), including the negative cases above.

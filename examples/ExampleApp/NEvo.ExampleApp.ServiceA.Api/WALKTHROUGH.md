# ServiceA.Api walkthrough: the Invoice reference module

`ServiceA.Api` is the reference module for NEvo authorization, from local roles (levels 1–2) to embedded IAM (level 3). An accountant may
read invoices of companies A and B, create and update in A, approve in B (up to an approval
limit of 10 000) and delete nothing. The handlers (`Invoicing/InvoiceCommands.cs`,
`Invoicing/InvoiceQueries.cs`) use only the common path — `authorizer.For<P>().Query(...)`,
`EnsureAsync`, `Option` terminals with `RequireSome` — and are identical in the three modes
below. Only the composition differs: `Invoicing/InvoicingServiceCollectionExtensions.cs`, and for
embedded IAM the `Iam` folder and a few lines of `Program.cs`.

| Mode | Where the access comes from | Trusted issuer |
|---|---|---|
| [`claims-roles`](#mode-claims-roles) | `role` claims of the token | `dotnet user-jwts` |
| [`local-roles`](#mode-local-roles) | configuration, by the token's `sub` | `dotnet user-jwts`, optionally also the identity host |
| [`embedded-iam`](#mode-embedded-iam) | ServiceA's IAM database, managed over `/iam` | the identity host (`NEvo.ExampleApp.Identity.Api`) |

| Concept | Where |
|---|---|
| Permissions, company scope, bindings, approval-limit condition | `Invoicing/InvoicePermissions.cs` |
| Message-level `[RequirePermission<T>]` and handler checks | `Invoicing/InvoiceCommands.cs`, `Invoicing/InvoiceQueries.cs` |
| Absent and invisible invoice give one `404` | `InvoiceNotFoundException`, `RequireSome` |
| JWT validation and the three modes | `Invoicing/InvoicingServiceCollectionExtensions.cs` |
| IAM database (provider, migrations) | `Iam/IamDatabase.cs`, `Migrations/Iam` |
| Client credentials for ServiceB | `ServiceBDispatch.cs` |
| Endpoints | `Routes.cs` |

Company ids used below: A = `00000000-0000-0000-0000-00000000000a`, B = `...0b`, C = `...0c`.

## Trusted claims source

The host validates every token itself. Roles and permissions are trusted **only** because of that
validation: headers and request data never supply them.

- **`claims-roles` and `local-roles`:** in Development the issuer is the host's own `dotnet user-jwts`
  signing key (user secrets); tokens carry `sub` and plain `role` claims. Outside Development the
  host needs an external trusted issuer (`Authentication:Schemes:Bearer:Authority` and
  `ValidAudiences`) and refuses to start if a development signing key is present.
- **`embedded-iam`:** the only issuer is the identity host
  (`Authentication:Schemes:NevoIdentity:Authority`), whose tokens carry `sub`, `principal_kind` and,
  after a sign-in with MFA, `amr`. A `user-jwts` token gives `401`.
- **`local-roles` with both:** set `Authentication__Schemes__NevoIdentity__Authority=https://localhost:7204`
  to accept the identity host as an additional issuer. The access still comes from configuration.

## Prerequisites

1. **SQL Server.** The host stores invoices (and the inbox/outbox) in SQL Server and applies its migrations at startup. Provide the
   connection string as `ConnectionStrings__ServiceASql`, for example with a local container:

   ```bash
   docker run -d --name servicea-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<Your_strong_password1>' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
   export ConnectionStrings__ServiceASql='Server=localhost,1433;Database=ServiceASql;User Id=sa;Password=<Your_strong_password1>;TrustServerCertificate=True'
   ```

   (The [Aspire AppHost](#all-services-with-aspire) injects the connection string.)
2. **`claims-roles` and `local-roles`: create the token before you start the host.** The project has a `UserSecretsId`; the first `dotnet user-jwts create` writes the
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

## Mode `embedded-iam`

ServiceA keeps roles, assignments and their audit in its own IAM database, a SQLite file
(`ConnectionStrings:ServiceAIam`) next to the SQL Server database of the invoices. It applies the
migrations of `Migrations/Iam` before it starts. The inbox stays in the business database: it
deduplicates the invoice commands and takes no part in the IAM transactions, so an IAM command
delivered twice runs twice. The identity host is a separate application with
its own accounts and its own IAM database: a role in one gives nothing in the other.

### 1. Start with the bootstrap settings

```bash
# terminal 1: accounts, login pages and tokens, https://localhost:7204
cd examples/ExampleApp/NEvo.ExampleApp.Identity.Api
export ConnectionStrings__IdentitySql='Server=localhost,1433;Database=IdentitySql;User Id=sa;Password=<Your_strong_password1>;TrustServerCertificate=True'
dotnet run --launch-profile https

# terminal 2: ServiceA, http://localhost:7205
cd examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api
export ConnectionStrings__ServiceASql='<as above>'
dotnet run --launch-profile embedded-iam
```

The identity host uses the ASP.NET Core development certificate (`dotnet dev-certs https --trust`).
Both hosts name the same first administrator, `Iam:Bootstrap:AdministratorSubject` = `user:admin`.
In ServiceA the bootstrap also gives them the business permissions in `Iam:Bootstrap:Grants`:
`invoices.read`, `.create`, `.update` and `.approve`, but **not** `invoices.delete`.

### 2. The administrator signs in

The identity host creates the account `admin` **without a password**, so none is in the repository:

1. Open <https://localhost:7204/Account/ForgotPassword> and enter `admin`. In Development the link
   is written to the log of the identity host (`Password reset link: /Account/ResetPassword?...`);
   with [Aspire](#all-services-with-aspire) it is in the mailbox, <http://localhost:7208>. Open it
   on `https://localhost:7204` and choose a password of at least 12 characters.
2. Open the Swagger UI of ServiceA, <http://localhost:7205>, choose **Authorize**, then **Identity**
   (client `web`, authorization code with PKCE), and sign in. The UI now sends the token.

For the `curl` calls below, copy the token from a request that the Swagger UI shows. Create the
accountant's account at the identity host (in Development; elsewhere see [below](#outside-development)):

```bash
ADMIN=<token of admin>
curl -X POST -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" \
  -d '{"accountId":"anna","userName":"anna","email":"anna@example.test"}' https://localhost:7204/iam/accounts
```

With [Aspire](#all-services-with-aspire) you can add the account in the admin console, <http://localhost:7207>, instead.

Anna sets a password the same way. Their token is valid but has no access yet: `/api/invoices` gives `403`.

### 3. The administrator gives the accountant access

`accountant` is a role template in code. The assignment is limited to companies A and B, with
create and update only in A and approve only in B:

```bash
curl -X POST -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" http://localhost:7205/iam/assignments -d '{
  "subject": { "kind": "user", "id": "anna" },
  "roleId": "accountant",
  "scope": { "dimensions": { "company": { "values": ["00000000-0000-0000-0000-00000000000a", "00000000-0000-0000-0000-00000000000b"], "unrestricted": false } } },
  "restrictions": {
    "invoices.create":  { "dimensions": { "company": { "values": ["00000000-0000-0000-0000-00000000000a"], "unrestricted": false } } },
    "invoices.update":  { "dimensions": { "company": { "values": ["00000000-0000-0000-0000-00000000000a"], "unrestricted": false } } },
    "invoices.approve": { "dimensions": { "company": { "values": ["00000000-0000-0000-0000-00000000000b"], "unrestricted": false } } }
  }
}'
```

Nobody can give more than they hold. The administrator does not hold `invoices.delete`, so this is
refused with `403`, and `GET /iam/audit?take=100` (`take` is required) shows the denied attempt:

```bash
curl -X POST -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" http://localhost:7205/iam/grants -d '{
  "subject": { "kind": "user", "id": "anna" },
  "permission": "invoices.delete",
  "scope": { "dimensions": { "company": { "values": ["00000000-0000-0000-0000-00000000000a"], "unrestricted": false } } }
}'
```

### 4. The accountant runs the scenario

Sign out in the Swagger UI (**Authorize**, **Logout**), use a private window to sign in as `anna`,
and make the [calls](#calls). The results are those of the other modes. Anna's existing token works:
the access is read from the IAM database, not from the token.

### Outside Development

Outside Development **management calls need a sign-in with MFA**. In ServiceA a token of a session
with only a password gets `403` on `/iam`, whatever its roles; the token of an MFA session has
`amr` = `mfa`. The identity host does not give an administrator a session without a second factor.
What to configure, besides an https address for every client:

- Identity host: `Iam:Identity:Issuer`, `SigningCertificate` and `EncryptionCertificate`; every
  redirect and post-logout URI in `Iam:Identity:TrustedRedirectUris` (required in Development too);
  a mail server in `Example:Smtp` (`Host`, `Port`, `EnableSsl`, `UserName`, `Password`, `From`) for the
  password links; the first account and the clients in `Example:Setup`.
- The first administrator enrolls with the **bootstrap enrollment code**. Put a random value of at
  least 32 characters in `Iam:Identity:BootstrapMfaEnrollmentCode` from a secret store. After the
  password, the login page asks for it ("Authorization code"), shows the authenticator key and the
  recovery codes, and then the administrator signs in again with the second factor. The code works
  only for the bootstrap administrator and only until they have enrolled once; remove it afterwards.
- Other administrators get a code from an administrator (`POST /iam/accounts/mfa-enrollment-code`).
  For a lost authenticator follow
  [Recovering a lost second factor](../../../docs/reference/packages/NEvo.Iam.Identity.md#recovering-a-lost-second-factor).

## Calling ServiceB

`POST /api/world` sends a command to ServiceB's `/api/messages/dispatch`. ServiceA calls it as itself,
with a client-credentials token of the identity host, never with the caller's token. ServiceB
requires a token (`401`) and the permission `serviceb.commands.run`, which its configuration gives
only to `service:servicea` (a user's token gets `403`).

This needs the identity host and one shared secret, which has no default. Outside Aspire set the
same value for both before you start them, and run ServiceB (`ConnectionStrings__ServiceBSql`):

```bash
export Example__Setup__Clients__servicea__Secret=<secret>   # identity host
export ServiceB__ClientSecret=<secret>                      # ServiceA
```

## All services with Aspire

The AppHost has one launch profile for each mode; it starts ServiceA with the profile of that name,
generates the client secret and keeps it in its user secrets:

```bash
dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost --launch-profile embedded-iam
```

It also starts the admin console of the identity host on <http://localhost:7207>. The console shows
the accounts and roles of the identity host, not the invoice roles, which are in ServiceA's own IAM
database.

## Calls

```bash
TOKEN=<token of anna>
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

`tests/NEvo.ExampleApp.Tests` starts this host with the values of its real launch profiles, on SQLite.
The same scenario runs in the three modes (`InvoiceScenarioTests`), including the negative cases
above, with real JWT validation. In `claims-roles` and `local-roles` a test key signs the tokens,
configured the way `user-jwts` does it. In `embedded-iam` the tokens come from the example identity
host in the same process and the access is given over `/iam`, as described here. Further tests cover
the refused delegation, MFA outside Development (`EmbeddedIamTests`) and ServiceB (`ServiceBDispatchTests`).

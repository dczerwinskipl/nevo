# PoC: distributing the IAM login and admin panel as separate blocks

Code to try and to judge, on the real IAM API. The login pages are already a part of `NEvo.Iam.Identity`; the admin console, its
name, folders and screens are not final.

The admin console is an application of its own. It redirects to IAM, IAM runs every sign-in step it has (password, MFA,
password reset), and the user comes back to the page they asked for. "Sign out" in the account menu is one click: it ends the
session at IAM and shows the sign-in page.

```bash
dotnet dev-certs https -ep ./cert/iam-poc.pfx -p iam-poc   # once
docker compose up --build -d
node demo-data.mjs                                         # once: four example applications, eight users with roles, MFA and history
# open http://localhost:5190 and sign in as admin / Admin123
# open http://localhost:8025 for the mail IAM sends: invitations and password resets

# The login pages, from the same image. A changed setting recreates the IAM container, which signs everybody out.
LOGIN_NAME="Baltic ID" LOGIN_COLOR="#0f766e" docker compose up -d     # another name and color; LOGIN_LOGO=<file in ./templates>
LOGIN_TEMPLATE=acme docker compose up -d                              # other pages: ./templates/acme
# PowerShell: $env:LOGIN_TEMPLATE="acme"; docker compose up -d
```

| Piece | Where | How to take or replace it |
| --- | --- | --- |
| Login pages | `NEvo.Iam.Identity` (NuGet, compiled pages embedded) | `MapNevoIamLogin()` |
| The same pages with another brand | configuration | `Iam:Identity:Login:Name`, `Logo`, `LogoDark`, `Color` |
| Other pages | a directory, see `templates/acme` | `Iam:Identity:Login:Template`, no rebuild |
| Own pages in .NET | - | `IIamSignInService`, `IIamAccountSelfService` |
| Admin console | static files, image `nevo-iam-admin-poc` | `config.json` names the IAM; set its public address with `IAM_URL` (default: port 7443 of the same host name) |
| Console inside a .NET host | `NEvo.Iam.AdminUi` (NuGet) | `MapNevoIamAdminUi("/admin")`, `Poc:Admin=true` here |

[IAM login pages](../../docs/usage/iam-login-pages.md) describes the settings, the contract and how to make a template.

`web/` holds both frontends. `host/` is an outside consumer: it references packages from the local `feed/` only.

## Where the code is

| Folder | What |
| --- | --- |
| `web/login` | the default login pages. One folder for each part of the flow (`sign-in`, `password`, `mfa`, `sign-out`), `layout` for the card around them, `contract.ts` for the screen model of .NET |
| `web/admin/features` | the console, one folder for each area: `users` (with `access` for roles and permissions of a user), `roles`, `applications`, `events`, `profile`. A folder has its requests (`api.ts`), queries (`data.ts`), screens, dialogs and texts (`messages.ts`) |
| `web/admin/app` | the entry, routes, navigation and account menu |
| `web/admin/shared` | what several features use: the HTTP client, the session, the page, section and row all screens share |
| `web/admin/made-up.ts` | everything the screens show and the API does not have |
| `web/shared` | used by both applications: languages, styles, the logo |
| `templates/acme` | a login template without React |
| `host` | IAM as a customer would host it. `ExampleApplication.cs` has the example permissions and roles, `PocSetup.cs` and `PublicAddress.cs` exist for the PoC only |
| `mailbox.mjs` | the link from the newest message to an address, for scripts and end-to-end tests |

A feature may use `shared` and another feature, `shared` uses no feature.

In `web`: `npm run typecheck`, `npm test`, `npm run build` for the console and `npm run build:login` for the login pages. The last
one writes `src/NEvo.Iam.Identity/Login/Template`, which is committed with the sources.

## E-mail

`Example:Smtp` sends password links to an SMTP server; without a host they go to the log. Here the server is
[Mailpit](https://mailpit.axllent.org), a test mailbox in a container: it accepts every message, delivers none and forgets them when the
container is recreated. A test reads the link over its API:

```js
const link = await nextLink('anna@example.test'); // from mailbox.mjs, before the step that sends the message
await inviteAnna();
await page.goto(await link());
```

The message is in Polish when the browser that caused it asks for Polish, else in English: IAM stores no language of an account.

`POC_MAILBOX` is the address of another mailbox. For a real server set `Example:Smtp:EnableSsl`, `UserName` and `Password`.

## On a phone or another computer

`compose.network.yaml` adds one more address; its header says what to put into `.env`. Signing in needs https on every address other than
localhost, so `network-cert.sh` makes a certificate and the browser warns about it once for the console and once for IAM. With Tailscale:

```bash
tailscale serve --bg --tcp 5190 tcp://127.0.0.1:5191       # console, https://<address>:5190
tailscale serve --bg --tcp 7443 tcp://127.0.0.1:7443       # IAM
tailscale serve --bg --tcp 8025 tcp://127.0.0.1:8025       # mailbox, http://<address>:8025
for port in 5190 7443 8025; do tailscale serve --tcp=$port off; done
```

Every device in the private network can then try `admin` / `Admin123` and read the links in the mailbox. Set `POC_ADMIN_PASSWORD` in `.env` for another password.

Without Docker: `npm ci && npm run build` in `web`, `bash pack.sh`, then
`ASPNETCORE_ENVIRONMENT=Development dotnet run --project host`.

Live: run `npm run dev` in `web` and start the host with `Iam__Identity__Login__Template=<full path of web/login/dev>`. The panel is
then at <http://localhost:5190>. With `NEVO_UI_REPO=<nevo-specflow checkout>` in `web/.env.local` both applications use the sources
of Nevo UI.

`@nevo/ui` and `@nevo/http-client` are tarballs in `web/vendor`, so a build needs no nevo-specflow checkout. For a new version run
`pnpm ui:pack --to <this folder>/web/vendor` in nevo-specflow, remove the old tarballs and update the two `file:` versions in
`web/package.json`.

The host sets the password policy in `PasswordPolicy` of `host/appsettings.json` (8 characters, upper and lower case, a digit) and the
page for a new password shows it. IAM's own default is stricter (12 characters and a symbol too) and it accepts no minimum below 8.

Five wrong passwords lock an account for a day (`Lockout`). A restart unlocks `admin`.

## What the console could not show

The API does not have these, so the console makes them up. All of it is in `web/admin/made-up.ts`; an empty file means that every value
is real:

- the description of a role
- when an application was last used
- which application a user signed in to
- which application a permission belongs to (the catalog has groups without a link to an application)
- how long a link to set a password works: the console assumes the default hour

An admin console usually has these too. The API does not, so ours leaves them out:

- first and last name: the console shows the username
- signing in with Microsoft or another provider, and linked accounts
- a list of sessions with devices: only "sign out everywhere" exists
- unlocking alone: a password reset unlocks the account too
- changing the e-mail or the username
- user groups: effective permissions come from roles and direct permissions only
- renaming or deleting a role, and changing the sign-out addresses of an application
- dates of an account: they come from the event log, which the console reads whole, because `/audit` has no filter
- the roles of all users: one request for each user
- codes for refusals: the reason is an English sentence, and a refused value is a 500. The console recognizes the common ones by their
  text (`reasons` in `web/admin/shared/FormDialog.tsx`) and shows the others in English
- what the signed-in user may do: `GET /iam/me` with the user's name, e-mail, MFA and permissions is in the example host
  (`OwnProfile.cs`), not in the library, and the console does not start without it. `web/admin/shared/rights.ts` is the only place that
  turns permissions into what the console shows. Once it is decided how fine the permissions are, the API could answer that itself,
  also for a single record (`canManage`)
- changing one's own password: the profile shows only MFA and permissions
- whether an account has a password: it comes from the event log, so without `iam.audit.read` an invited user looks active
- a list of companies: the console suggests those already used in somebody's access
- whether a message was delivered: "sent" means that IAM accepted it
- refusing an e-mail address that another account has: the console only warns, and a password reset by that address sends nothing

Changing the companies of a role or a permission assigns it again and then revokes the old one: two requests, no transaction. An
assignment with `restrictions` (a permission that applies to less than its role) would lose them, so the console only says that it has
them.

The console reads at most 500 accounts and the oldest 20,000 events. Beyond that users are missing and statuses are out of date.

An application can use only the redirect addresses in `Iam:Identity:TrustedRedirectUris`. `host/appsettings.json` has those of the example
applications.

## What the PoC found

- The ID token has no `name` and there is no userinfo endpoint, so the console reads the user's name from its access token.
- After setting a password a user goes to the root of the host, here the console. Somebody without rights to it sees their own
  profile there; the link has no application to return to.
- Language and theme chosen in the console do not reach the sign-in page (another origin). `ui_locales` would carry the language.
- IAM has no external identity providers yet, so the pages show the password and MFA only.
- The login bundle is 793 kB (246 kB gzip) for a form: `@nevo/ui` tree-shakes poorly.
- Nothing checks that the committed login pages match their sources in `web/login`. A build job with Node could.
- The container needs persistent data protection keys, real certificates and migrations before it is more than a test.

## Defects in Nevo UI

The console works around these with classes:

- The mobile sheet of `AppWorkspace` hides its overflow, so `position: sticky` does not work inside it (the save bar in `features/roles/RolePermissions.tsx`).
- `AppWorkspace` draws the page anew when it goes from one column to two, for example when a phone is turned, so an open dialog closes and its fields are lost. The role page keeps its unsaved change above the workspace (`features/roles/RolePage.tsx`).

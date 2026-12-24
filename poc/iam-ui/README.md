# IAM admin console and login pages

The login pages are a part of [`NEvo.Iam.Identity`](../../docs/usage/iam-login-pages.md); their sources are here. The admin console is a
proof of concept: the concept is accepted, and [what is missing](#before-the-console-is-a-package) stands between it and a package.

The console is an application of its own. It redirects to IAM, IAM runs every step of the sign-in, and the user comes back to the page
they asked for. "Sign out" ends the session at IAM and shows the sign-in page.

## Running it

```bash
dotnet dev-certs https -ep ./cert/iam-poc.pfx -p iam-poc   # once
docker compose up --build -d
node demo/demo-data.mjs                                    # once: four example applications, eight users with roles, MFA and history
```

| Address | What |
| --- | --- |
| <http://localhost:5190> | the console; sign in as `admin` / `Admin123` |
| <https://localhost:7443> | IAM. It also serves the console itself, at `/admin` |
| <http://localhost:8025> | the mailbox with the invitations and password links ([Mailpit](https://mailpit.axllent.org)); nothing leaves this computer |

The [Aspire example](../../docs/usage/example-app-walkthrough.md#the-admin-console) runs the console with the example identity host.

Without Docker: `npm ci && npm run build` in `web`, then `ASPNETCORE_ENVIRONMENT=Development dotnet run --project host`.

## Where the code is

| Folder | What |
| --- | --- |
| `web/login` | the default login pages. One folder for each part of the flow (`sign-in`, `password`, `mfa`, `sign-out`), `layout` for the card around them, `contract.ts` for the screen model of .NET |
| `web/admin/features` | the console, one folder for each area: `users` (with `access` for roles and permissions of a user), `roles`, `applications`, `events`, `profile`. A folder has its requests (`api.ts`), queries (`data.ts`), screens, dialogs and texts (`messages.ts`) |
| `web/admin/app` | the entry, routes, navigation and account menu |
| `web/admin/shared` | what several features use: the HTTP client, the session, the page, section and row all screens share |
| `web/admin/made-up.ts` | everything the screens show and the API does not have |
| `web/shared` | used by both applications: languages, styles, the logo |
| `NEvo.Iam.AdminUi` | the console embedded in a .NET library: `app.MapNevoIamAdminUi("/admin")` |
| `host` | an IAM to try it on. `ExampleApplication.cs` has example permissions and roles; `PocSetup.cs`, `PublicAddress.cs` and `PlainHttpRedirect.cs` make trying it easier |
| `docker` | the web server of the console image, and the certificate for another address |
| `demo` | example data, and `mailbox.mjs`, which reads a link from the mailbox for scripts and end-to-end tests |

A feature may use `shared` and another feature, `shared` uses no feature.

## Working on it

In `web`: `npm run typecheck`, `npm test`, `npm run build` for the console and `npm run build:login` for the login pages. The last
one writes `src/NEvo.Iam.Identity/Login/Template`, which is committed with the sources.

For live reload run `npm run dev` in `web` and start the host with `Iam__Identity__Login__Template=<full path of web/login/dev>`. With
`NEVO_UI_REPO=<nevo-specflow checkout>` in `web/.env.local` both applications use the sources of Nevo UI.

`@nevo/ui` and `@nevo/http-client` are tarballs in `web/vendor`, so a build needs no nevo-specflow checkout. For a new version run
`pnpm ui:pack --to <this folder>/web/vendor` in nevo-specflow, remove the old tarballs and update the two `file:` versions in
`web/package.json`.

The host has a weaker password policy than IAM's default (`PasswordPolicy` in `host/appsettings.json`), and five wrong passwords lock an
account for a day. A restart unlocks `admin`.

## On a phone or another computer

`compose.network.yaml` adds one more address; its header says what to put into `.env`. Signing in needs https on every address other than
localhost, so `docker/network-cert.sh` makes a certificate and the browser warns about it once for the console and once for IAM. With
Tailscale:

```bash
tailscale serve --bg --tcp 5190 tcp://127.0.0.1:5191       # console, https://<address>:5190
tailscale serve --bg --tcp 7443 tcp://127.0.0.1:7443       # IAM
tailscale serve --bg --tcp 8025 tcp://127.0.0.1:8025       # mailbox, http://<address>:8025
for port in 5190 7443 8025; do tailscale serve --tcp=$port off; done
```

Every device in the private network can then try the default password; `POC_ADMIN_PASSWORD` in `.env` sets another one.

## Before the console is a package

**Made-up data has to go.** The API does not have these, so `web/admin/made-up.ts` invents them. When the file is empty, every value on
the screens is real:

- the description of a role
- when an application was last used
- which application a user signed in to
- which application a permission belongs to (the catalog has groups without a link to an application)
- how long a link to set a password works: the console assumes the default hour

**The API needs:**

- what the signed-in user may do. `GET /iam/me` with the name, e-mail, MFA and permissions is in the example host (`OwnProfile.cs`), not
  in the library, and the console does not start without it. `web/admin/shared/rights.ts` turns permissions into what the console shows
- filters for `/audit`, and the roles of all users in one request. The console reads the oldest 20,000 events and at most 500 accounts,
  and asks for the roles of each user. Beyond that users are missing and statuses are out of date
- codes for refusals: the reason is an English sentence, and a refused value is a 500. The console knows the common ones by their text
  (`reasons` in `web/admin/shared/FormDialog.tsx`)
- changing where a role or a permission applies. The console assigns it again and revokes the old one: two requests, no transaction. An
  assignment with `restrictions` would lose them, so the console only says that it has them
- the dates of an account and whether it has a password. They come from the events, so without `iam.audit.read` an invited user looks
  active
- a check of duplicate e-mail addresses, the delivery status of a message, and a list of companies

**An admin console usually also has:** first and last names, external sign-in providers, a list of sessions with devices, unlocking
without a new password, changing the e-mail or username, changing one's own password, user groups, renaming and deleting a role.

**The code needs:**

- an owner's decision on the package: its name, its place under `src`, and the source of `@nevo/ui` in a release
- a maintained OpenID Connect client in place of `web/admin/shared/session.ts`. That file has PKCE and `state`, but no `nonce` and no
  check of the ID token, which it only hands back at sign-out. With the choice of the client comes a decision: tokens in the memory of
  the browser, as now, or a small backend that keeps them. When the access token has expired (30 minutes), the console signs in again
  without a question, and a form that was open is lost
- a build job that compiles `web` and compares the committed login pages with their sources
- tests of the console in a browser
- a smaller login bundle: 793 kB (246 kB gzip) for a form, because `@nevo/ui` tree-shakes poorly
- the language and theme of the console on the login pages, which are on another origin. `ui_locales` would carry the language
- the user's name in the ID token; the console reads it from the access token

**Nevo UI needs two fixes in `AppWorkspace`,** which the console works around: its mobile sheet hides the overflow, so
`position: sticky` does not work inside it (`features/roles/RolePermissions.tsx`), and it draws the page anew when it goes from one
column to two, so an open dialog closes and loses its fields.

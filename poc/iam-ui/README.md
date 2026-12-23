# PoC: distributing the IAM login and admin panel as separate blocks

Code to try and to judge, on the real IAM API. Names, folders and screens are not final, and nothing in `src/` changes.

The admin console is an application of its own. It redirects to IAM, IAM runs every sign-in step it has (password, MFA,
password reset), and the user comes back to the page they asked for. "Sign out" in the account menu is one click: it ends the
session at IAM and shows the sign-in page. IAM asks "Do you want to sign out?" only when a link of another site leads there. The sign-in pages are a part of IAM; ours are the
default theme.

```bash
dotnet dev-certs https -ep ./cert/iam-poc.pfx -p iam-poc   # once
docker compose up --build -d
node demo-data.mjs                                         # once: four example applications, eight users with roles, MFA and history
# open http://localhost:5190 and sign in as admin / Admin123
docker compose logs iam | grep "Password reset link"       # invitations and resets are written here, no mail is sent

LOGIN_THEME=acme docker compose up -d              # the same image, another theme; PowerShell: $env:LOGIN_THEME="acme"; docker compose up -d
```

| Piece | Where | How to take or replace it |
| --- | --- | --- |
| Sign-in and sign-out pages | `NEvo.Iam.LoginUi` (NuGet, theme embedded) | `AddNevoIamLoginUi()`, `MapNevoIamLoginUi()` |
| Another theme | a directory with `login.js` and `login.css`, see `themes/acme` | `Login:Theme`, no rebuild |
| Another renderer | `ILoginScreenRenderer` in .NET, see `host/OwnLoginScreenRenderer.cs` | `Login:Renderer=own` in this host |
| Own pages | - | `IIamSignInService`, as today |
| Admin console | static files, image `nevo-iam-admin-poc` | `config.json` names the IAM |
| Console inside a .NET host | `NEvo.Iam.AdminUi` (NuGet) | `MapNevoIamAdminUi("/admin")`, `Poc:Admin=true` here |

`web/` holds both frontends. `host/` is an outside consumer: it references packages from the local `feed/` only.

## Where the code is

| Folder | What |
| --- | --- |
| `web/login` | the pages of IAM: `LoginApp.tsx` has all of them, `screen.ts` is the contract with .NET |
| `web/admin` | the console. `api.ts` every request, `data.ts` a user put together from accounts and events, `parts.tsx` the page, section and row all screens share, then one file for each screen. `made-up.ts` has everything the screens show and the API does not have |
| `web/design` | the accepted mocks, without an API |
| `host` | IAM as a customer would host it. `ExampleApplication.cs` has the example permissions and roles, `PocSetup.cs` and `PublicAddress.cs` exist for the PoC only |

## On a phone or another computer

`compose.network.yaml` adds one more address; its header says what to put into `.env`. Signing in needs https on every address other than
localhost, so `network-cert.sh` makes a certificate and the browser warns about it once for the console and once for IAM. With Tailscale:

```bash
tailscale serve --bg --tcp 5190 tcp://127.0.0.1:5191       # console, https://<address>:5190
tailscale serve --bg --tcp 7443 tcp://127.0.0.1:7443       # IAM
tailscale serve --tcp=5190 off && tailscale serve --tcp=7443 off
```

Every device in the private network can then try `admin` / `Admin123`. Set `POC_ADMIN_PASSWORD` in `.env` for another password.

Without Docker: `npm ci && npm run build` in `web`, `bash pack.sh`, then
`ASPNETCORE_ENVIRONMENT=Development dotnet run --project host`.

Live on the Nevo UI sources: put `NEVO_UI_REPO=<nevo-specflow checkout>` into `web/.env.local`, run `npm run dev` in `web`, and
start the host with `Login__DevServer=http://localhost:5190`. The panel is then at <http://localhost:5190>.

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

The mocks have these, the API does not, and the console leaves them out:

- first and last name: the console shows the username
- signing in with Microsoft or another provider, and linked accounts
- a list of sessions with devices: only "sign out everywhere" exists
- unlocking alone: a password reset unlocks the account too
- changing the e-mail or the username
- user groups: effective permissions come from roles and direct permissions only
- renaming or deleting a role, and changing the sign-out addresses of an application
- dates of an account: they come from the event log, which the console reads whole, because `/audit` has no filter
- the roles of all users: one request for each user
- codes for refusals: the reason is an English sentence, and a refused value is a 500. The console recognizes two sentences, a taken
  client ID and an address that is not trusted

Changing the companies of a role or a permission assigns it again and then revokes the old one: two requests, no transaction.

An application can use only the redirect addresses in `Iam:Identity:TrustedRedirectUris`. `host/appsettings.json` has those of the example
applications.

## What the PoC found

- One-click sign-out needs `id_token_hint`. `NEvo.Iam.Identity` ignores it and always asks; the PoC's own endpoint accepts it for the
  signed-in user. This belongs in the library.
- The ID token has no `name` and there is no userinfo endpoint, so the console reads the user's name from its access token.
- Language and theme chosen in the console do not reach the sign-in page (another origin). `ui_locales` would carry the language.
- The sign-out page is HTML inside `NEvo.Iam.Identity` (`IamTokenEndpoints.LogoutAsync`), while the sign-in pages are in the example
  host. The PoC maps its own `/connect/logout` before it. The library should hand both to one renderer.
- IAM has no external identity providers yet, so the pages show the password and MFA only.
- The login bundle is 762 kB (234 kB gzip) for a form: `@nevo/ui` tree-shakes poorly.
- The container needs persistent data protection keys, real certificates and migrations before it is more than a test.

## Defects in Nevo UI

The console works around these with classes:

- `CheckboxField`: the label is 2 px above the centre of the box (`web/admin/role.tsx`).
- The mobile sheet of `AppWorkspace` hides its overflow, so `position: sticky` does not work inside it (the save bar in `web/admin/role.tsx`).

## Missing in Nevo UI

`web/shared/from-specflow/` holds copies of SpecFlow code that `@nevo/ui` should offer. When a part moves there, SpecFlow and this
application both use it and the copy goes away.

| Part | SpecFlow source | What Nevo UI needs |
| --- | --- | --- |
| Logo: mark, wordmark, palette | `brand/nevo/{NevoMark,NevoBrandLogo,palette}` | the brand components, with `product` as a prop |
| Product navigation: logo header, link list, account footer | layout inside `app/navigation/ProductNavigation.tsx` | a frame with `brand`, items and `footer`; the Specification parts stay in SpecFlow |
| Account menu | `app/AccountMenu.tsx` | user name, sign-out action and labels as props, no session type |
| Theme choice in a menu | `app/ThemeMenuItems.tsx` | labels as props; `useTheme` is there already |
| Language choice in a menu, and the button for pages without navigation | `i18n/LocaleMenu.tsx` | locales, value and labels as props, no i18n library |
| Card page with logo and language, and its title | `app/StandaloneScreenLayout.tsx` | a header slot is there (`StandaloneShell`); the title block is not |
| Closing the drawer and moving the focus after navigation | `app/navigation/useNavigationFocus.ts` | a function without the router; the application calls it |

Already in Nevo UI and used from there: `AppShell`, `StandaloneShell`, `NavigationRow`, `ScrollArea`, `Separator`, `Menu`, workspace
and page header, table, dialog, fields. The labels of the copied parts are copied too (`web/shared/i18n.ts`).

# IAM login pages and admin console

The front end of IAM: React and Nevo UI, one npm project with two applications.

- **The login pages** are a part of [`NEvo.Iam.Identity`](../../docs/usage/iam-login-pages.md), which embeds their compiled files.
- **The admin console** is an application of its own. It redirects to IAM, IAM runs every step of the sign-in, and the user comes back to
  the page they asked for. "Sign out" ends the session at IAM and shows the sign-in page. It is not a package yet:
  [what is missing](#before-the-console-is-a-package).

[`examples/IamConsole`](../../examples/IamConsole/README.md) runs both in Docker with example users.

## Where the code is

| Folder | What |
| --- | --- |
| `login` | the default login pages. One folder for each part of the flow (`sign-in`, `password`, `mfa`, `sign-out`), `layout` for the card around them, `contract.ts` for the screen model of .NET |
| `admin/features` | the console, one folder for each area: `users`, `access` (the roles and permissions of a user), `roles`, `applications`, `events`, `profile` |
| `admin/app` | the entry, routes, navigation and account menu |
| `admin/shared` | what several features use: the HTTP client and the session, `page` with the layout of all screens, `form` with their dialogs and fields |
| `admin/made-up.ts` | everything the screens show and the API does not have |
| `shared` | used by both applications: languages, styles, the logo |

In a feature each screen or operation has its folder, with its components, hooks and rules: `users/list`, `users/invite`, `roles/permissions`.
A component describes the screen. State that changes together is one object in a hook of its own (`useInvitation`, `useScopeDraft`), and
rules that need no React are functions with tests beside them (`filters.ts`, `newClient.ts`, `scopeLimits.ts`).

A feature may use `shared`, and another feature through its `index.ts`; `shared` uses no feature. Only `admin/app/router.tsx` takes the
pages from their folders. [`src/NEvo.Iam.AdminUi`](../../src/NEvo.Iam.AdminUi) embeds the
compiled console in a .NET library: `app.MapNevoIamAdminUi("/admin")`. Any web server can serve it too.

## Working on it

`npm run typecheck`, `npm test`, `npm run build` for the console and `npm run build:login` for the login pages. The last
one writes `src/NEvo.Iam.Identity/Login/Template`, which is committed with the sources.

For live reload run `npm run dev` and start the host with `Iam__Identity__Login__Template=<full path of login/dev>`. With
`NEVO_UI_REPO=<nevo-specflow checkout>` in `.env.local` both applications use the sources of Nevo UI.

`@nevo/ui` and `@nevo/http-client` are tarballs in `vendor`, so a build needs no nevo-specflow checkout. For a new version run
`pnpm ui:pack --to <this folder>/vendor` in nevo-specflow, remove the old tarballs and update the two `file:` versions in
`package.json`.

## Before the console is a package

**Made-up data has to go.** The API does not have these, so `admin/made-up.ts` invents them. When the file is empty, every value on
the screens is real:

- the description of a role
- when an application was last used
- which application a user signed in to
- which application a permission belongs to (the catalog has groups without a link to an application)
- how long a link to set a password works: the console assumes the default hour

**The API needs:**

- what the signed-in user may do. `GET /iam/me` with the name, e-mail, MFA and permissions is in the example host (`OwnProfile.cs`), not
  in the library, and the console does not start without it. `admin/shared/rights.ts` turns permissions into what the console shows
- filters for `/audit`, and the roles of all users in one request. The console reads the oldest 20,000 events and at most 500 accounts,
  and asks for the roles of each user. Beyond that users are missing and statuses are out of date
- codes for refusals: the reason is an English sentence, and a refused value is a 500. The console knows the common ones by their text
  (`reasons` in `admin/shared/form/ActionError.tsx`)
- changing where a role or a permission applies. The console assigns it again and revokes the old one: two requests, no transaction. An
  assignment with `restrictions` would lose them, so the console only says that it has them
- a version of a role. Saving sends all its permissions, so of two administrators who save at the same moment the last one wins
- the dates of an account and whether it has a password. They come from the events, so without `iam.audit.read` an invited user looks
  active
- a check of duplicate e-mail addresses, the delivery status of a message, and a list of companies

**An admin console usually also has:** first and last names, external sign-in providers, a list of sessions with devices, unlocking
without a new password, changing the e-mail or username, changing one's own password, user groups, renaming and deleting a role.

**The code needs:**

- an owner's decision on the package: its name, its place under `src`, and the source of `@nevo/ui` in a release
- a maintained OpenID Connect client in place of `admin/shared/session.ts`. That file has PKCE and `state`, but no `nonce` and no
  check of the ID token, which it only hands back at sign-out. With the choice of the client comes a decision: tokens in the memory of
  the browser, as now, or a small backend that keeps them. When the access token has expired (30 minutes), the console signs in again
  without a question, and a form that was open is lost
- a build job that compiles this folder and compares the committed login pages with their sources
- tests of the console in a browser
- a smaller login bundle: 793 kB (246 kB gzip) for a form, because `@nevo/ui` tree-shakes poorly
- the language and theme of the console on the login pages, which are on another origin. `ui_locales` would carry the language
- the user's name in the ID token; the console reads it from the access token

**Nevo UI needs two fixes in `AppWorkspace`,** which the console works around: its mobile sheet hides the overflow, so
`position: sticky` does not work inside it (`admin/features/roles/permissions/SaveBar.tsx`), and it draws the page anew when it goes from one
column to two, so an open dialog closes and loses its fields.

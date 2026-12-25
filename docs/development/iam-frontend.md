---
id: development.iam-frontend
type: engineering
title: IAM front end
status: current
scope: web
area: web
read_when:
  - changing the admin console or the login pages in web/iam
  - adding a feature, a screen or an operation to the console
  - using data of one feature of the console in another
  - reviewing React code of this repository
summary: >
  Conventions of the front end in web/iam: features split by operation, read models, the allowed directions
  between features and the test that checks them, ownership of state, requests, application start and tests.
related:
  - development.ui-design
  - development.nevo-ui
  - development.testing
  - development.package-boundaries
---

# IAM front end

`web/iam` has the login pages (`login`) and the admin console (`admin`). What both use is in `shared`. The two do not import each
other. This document has the rules for code; [the README](../../web/iam/README.md) says how to run it and what the console still lacks.

## A feature

A feature is one area of the console: `users`, `access` (the roles and permissions of a user), `roles`, `applications`, `events`,
`profile`. Inside, code is grouped by what the user does. There are no `components`, `hooks` or `utils` folders.

```text
admin/features/roles/
  read-model/       what anybody may read about roles
    index.ts        the only way in
    api.ts          types and GET requests
    queries.ts      hooks with the cached data
    byApplication.ts  a projection several screens need
  list/  page/  create/  permissions/  users/     one folder for each screen or operation
  api.ts            requests that change something
  index.ts          components and behaviour other features may use; only when there are any
  messages.ts       texts in English and Polish
```

A folder of an operation has all of it: the component, its hook and its rules. For example `applications/secret` has both dialogs of a
secret and the rule for its date, whichever page opens them. Code moves up to the feature when a second operation needs it, and to
`admin/shared` when a second feature needs it and it says nothing about users, roles or applications.

## Read models

A read model lets a feature use another feature's data without its screens. It has:

- the types of what the API returns, and the requests that read them
- the query keys and the hooks around them
- projections that more than one feature or screen needs, such as `heldRoles` or `holdersOf`

It has no writes, components, dialogs, translated texts, formatting or icons. A rule of one operation or one screen stays with it, also when
it only computes something from this data: which values the scope field offers is in `access/scope`, which events the log shows is in
`events/page`. Before you add a function to a read model, name the second place that uses it.

A read model says when it does not know everything. `useHolders` reads the access of each user, so it returns an `error` when one of
these requests fails. A screen must not show such a partial list or count as if it was complete.

## Directions

| Code | May import |
| --- | --- |
| `admin/app/router.tsx`, `admin/app/messages.ts` | the pages and texts of all features |
| the rest of `admin/app` | `index.ts` and read models of features, `admin/shared` |
| a feature | its own files, every read model, `admin/shared`, `admin/made-up.ts`, and `index.ts` of the features on the list |
| a read model | the read models on the list, `admin/shared/api`, `admin/shared/rights.ts`, `admin/made-up.ts`, React and the query library |
| `admin/made-up.ts` | `admin/shared` |
| `admin/shared` | itself and `shared` |
| `login` | itself and `shared` |

Except for the read models, all of them may also import `shared` and the `dependencies` of `package.json`.

The features and read models on the list, as of now:

```mermaid
graph LR
  applications --> roles --> access
  users --> access
  users --> events
  subgraph read models
    access-rm[access] --> users-rm[users] --> events-rm[events]
    roles-rm[roles]
    applications-rm[applications]
  end
```

[`architecture/rules.ts`](../../web/iam/architecture/rules.ts) has the lists and rules, and `npm test` fails on an import that breaks them or
on a cycle. `import type` counts as an import. It also fails on code outside the folders of this table, on an alias, on an `import()` whose
address is not a plain text, and on a write in a read model.

When the test refuses an import:

1. If you need data, import the other feature's `read-model`. If the data is not there and another place needs it as well, move it there.
2. If you need a component or a dialog of the other feature, export it from that feature's `index.ts`. When the direction is new, add it to
   the list in the same change and say why in the pull request.
3. If the new direction would close a cycle, one of the two features has code that belongs to the other. Move it. Never add an exception to
   the rules for a single file.

A feature sends requests only from its `api.ts` files, so the addresses of the API are easy to find. The one of the signed-in user, `/me`, is in
`admin/shared/profile.ts`, and `readAll` in `admin/shared/api/pages.ts` reads a list that the API gives in pages. `api.ts` has functions with
typed arguments and nothing else; a layer of services or repositories on top would only repeat it.

## State and hooks

- **One owner.** State lives in the lowest component that exists as long as the state has to. The changes to a role outlast its tabs, so
  `RolePage` calls `useRoleEdit` and hands the result to the tab.
- **What changes together is one hook.** `useRoleEdit` has the changes, their save and its refusal, because a save clears the changes and
  blocks new ones. It has nothing about tabs, dialogs or loading. A hook that returns everything a page needs is too large.
- **Compute, do not copy.** A value that follows from data is computed while rendering. No effect copies a query into `useState`; a draft
  has only what the user changed.
- **An answer belongs to its request.** By the time it comes, another role can be open. Pass the id and everything else the answer needs as
  variables of the mutation, and do not read them from the current page.
- **Rules are functions.** A condition or a transformation with a business meaning is a function without React in a file with its name,
  with a test beside it: `holdersOf`, `dimensionsOf`, `newClient`. The hook only brings the data. One expression used once can stay in the
  component; do not make a file for it.

## Writes and the cache

A mutation is in the folder of its operation. After it, invalidate what it changes, without waiting for the new data: the form is free as
soon as the write is done. A change of a role reaches the access of users, their effective permissions and the log, so `useRoleEdit`
invalidates everything. When the old state would show up before the new one is loaded, put the new one into the cache first.

## Start

A module does nothing when it is imported: it sends no request and reads no address. `admin/app/start.ts` loads `config.json`, signs in and loads the
profile, in this order, and `main.tsx` shows any failure on one screen with a way to try again. `currentConfig()` and `currentProfile()`
throw when something asks for them earlier.

## Look and texts

[Designing a screen](ui-design.md) says what a screen shows and how it is checked, and [Using Nevo UI](nevo-ui.md) which component to use, how to style
it and what to do when one is missing. Every text is in `messages.ts` in both languages; the type checker finds a missing one.

`admin/made-up.ts` has everything the screens show and the API does not return. Nothing else may invent data.

## Tests

`npm test` runs all of them. A test is beside the code it checks.

| What | How |
| --- | --- |
| a rule | a plain function call, without React |
| a hook with requests or a sequence of steps | `renderHook` in jsdom with the fake IAM of `admin/test-support` |
| something that depends on what is mounted, such as a change of tabs during a save | the whole page with `renderPage` and the fake IAM |
| directions and cycles | `architecture/architecture.test.ts` |
| how the compiled console is served | `tests/NEvo.Iam.AdminUi.Tests` |

For an operation that saves something, test the refusal, what the user can do before the answer comes, and what happens when they are somewhere
else by then. The fake IAM leaves every write open until the test accepts or refuses it. Nothing here tests the look: open the screens on
a wide and a narrow window in both languages.

## Commands

Run in `web/iam`, with Node 24:

```bash
npm ci
npm run typecheck
npm test
npm run build          # the console, into dist/admin
npm run build:login    # the login pages, into src/NEvo.Iam.Identity/Login/Template
```

`dist` is not in the repository. The compiled login pages are, so a .NET build needs no Node: commit them with every change of `login` or
`shared`. These two projects embed the console and are not in `NEvo.sln`; build the console first:

```bash
dotnet test tests/NEvo.Iam.AdminUi.Tests
dotnet build examples/IamConsole/NEvo.IamConsole.Host
```

The `web` job in `.github/workflows/dotnet.yml` runs all of this from a clean checkout, and fails when the committed login pages are not what
their sources compile to.

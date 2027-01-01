---
id: development.react-code
type: engineering
title: React code
status: current
scope: web
area: web
read_when:
  - writing or moving React code in any front end of this repository
  - deciding whether something is a hook, a component, a function or plain state
  - starting a new front end or a new feature of one
  - reviewing the structure of React code
summary: >
  How React code is divided in every front end of this repository: feature slices by operation, what a hook is for and
  when not to write one, cohesion, ownership of state, rules as functions, made-up data, and the questions of a review.
related:
  - development.iam-frontend
  - development.ui-design
  - development.nevo-ui
---

# React code

These rules apply to every front end in this repository. [IAM front end](iam-frontend.md) shows them in a working application, with its
own list of features, directions and commands. A new front end starts with the same structure and gets a document like that one when it has
rules of its own. Where the front end of an application stands, and how it is hosted, is in
[Application modules](../usage/application-modules.md).

One idea is behind all of them: **what changes for the same reason is in one place, and nothing else is there.**

## Feature slices

```text
app/                 start, routes, navigation: the only place that knows all features
features/<feature>/
  read-model/        what other features may read about this one: types, GET requests, query hooks, shared projections
  <operation>/       everything of one operation or screen: component, its hook, its rules, their tests
  api.ts             requests that change something
  index.ts           components other features may use; only when there are any
  messages.ts        texts in English and Polish
shared/              parts without knowledge of any feature
```

- **A slice is what the user does**, such as `reservations/confirm`, not a technical kind. There are no folders `components`, `hooks`,
  `utils`, `services` or `types`, in a feature or at the top.
- **Start in the folder of the operation.** Code moves up to the feature when a second operation needs it, and to `shared` when a second
  feature needs it and it says nothing about either. Name that second user before you move it. Two similar pieces that change for
  different reasons stay two.
- **Directions go down:** `app` → features → read models → `shared`. A feature takes another one's data only from its `read-model`, and its
  components only from its `index.ts`. There are no cycles.
- **A test guards the directions.** A new front end takes over the one of `web/iam/architecture` with its own list, before its second feature.

## What a hook is for

A hook has one behaviour with state, effects or requests, and is named after it: `useRoleEdit`, `useAvailability`. It is in the folder of
the operation that uses it.

| Situation | Where it goes |
| --- | --- |
| one or two independent values of the view: a menu is open, which tab is shown | `useState` in the component |
| several values that change together: a draft, its save and its refusal | one hook with one state object or a reducer |
| a request, a subscription, a timer, something with a sequence of steps | a hook; the component does not see how it works |
| a value that follows from props, state or data | computed while rendering, no state and no effect |
| a condition or a transformation with a business meaning | a plain function in a file with its name, tested without React |
| the same few lines of markup and state in two places | a component, not a hook |

**A component reads like the screen.** It takes what the hooks return and says what is shown. When it has mutations, effects or several
connected `useState` in it, that behaviour belongs in a hook beside it.

**A hook is not a drawer.** Moving everything a page has into `useReservationPage` only gives the pile another address. These are signs that
a hook has no cohesion:

- its name is a page, a component or a word like `Data`, `Logic`, `Handlers`, `Actions`, `State`
- it returns parts that do not need each other, or the component passes one half here and the other half there
- one part of it could be deleted without a change in the rest
- it has an option that switches off a part of it

```tsx
// Not like this: four things that have nothing in common, held together by a page
const { reservation, tab, setTab, isCancelOpen, openCancel, save, isSaving } = useReservationPage(id);

// Like this: one hook for each behaviour, and plain state for the view
const reservation = useReservation(id);            // read model
const period = usePeriodChange(reservation);       // draft, save and refusal: they change together
const [tab, setTab] = useState<Tab>('details');    // nobody else needs it
```

Do not divide the other way either. A hook around one `useState`, or one that is called once and only renames another, adds a file and no
meaning. Split a hook or a component when a part has its own reason to change, not at a number of lines. A file above about 300 lines is a
reason to look for such a part.

## State

- **One owner.** State lives in the lowest component that exists as long as the state has to. An unsaved role outlasts the tabs of its
  page, so in the console `RolePage` calls `useRoleEdit` and hands the result to the tab.
- **What changes together is one state.** `useRoleEdit` has the changes, their save and its refusal, because a save clears the changes and
  blocks new ones. It has nothing about tabs, dialogs or loading. States that exclude each other are one value with a `kind`, not three
  booleans.
- **Compute, do not copy.** No effect copies a query or a prop into `useState`; a draft has only what the user changed.
- **An answer belongs to its request.** By the time it comes, another record can be open. Pass the id and everything else the answer needs
  as variables of the mutation, and do not read them from the current page.
- **Effects connect to the world outside React**: a subscription, the title of the document, a measured size. What follows from a click is
  in the handler of the click.
- **Rules are functions**, such as `holdersOf`, `dimensionsOf` and `newClient` in the console, with a test beside them. The hook only brings
  the data. One expression used once can stay in the component; do not make a file for it.

## Made-up data

A screen may be built before its data exists. Then:

- everything invented is in one file, `made-up.ts`, and nothing else may invent data
- in new code it has the shape the screen will get and comes in through the read model or `api.ts`, so connecting the API changes these files and no
  component
- it covers the states of the screen too: none, many, very long, refused, failed
- it is easy to find what is still made up. When the API is connected, the entry is deleted in the same change

## Review of the structure

Answer these about the changed code; each "no" is a finding with the place and what will go wrong there:

1. Can you say in one sentence without "and" what each new hook, component and function does?
2. Is everything of the operation in its folder, and does everything moved up have a second user?
3. Can you follow the component without knowing how its requests and saves work?
4. Does each piece of state have one owner that lives as long as it has to?
5. What happens to a draft and to a save on its way when the tab, the page or the record changes, and does a test show it?
6. Is nothing kept that could be computed, and does no effect do the work of a handler?

---
id: development.nevo-ui
type: engineering
title: Using Nevo UI
status: current
scope: web
area: web
read_when:
  - choosing a component for a screen in web/iam or examples/BookingSystem/NEvo.Booking.Ui
  - styling something with Tailwind or a token of Nevo UI
  - a component of Nevo UI does not do what a screen needs
  - updating the tarball of @nevo/ui
summary: >
  Rules for using the Nevo UI design system as its client: what belongs to it and what to us, which component fits which
  job, styling with its tokens, what to do when something is missing, and how to take a new version.
related:
  - development.ui-design
  - development.iam-frontend
  - development.booking-frontend
---

# Using Nevo UI

`@nevo/ui` is the design system of the Nevo products. It is made in
[nevo-specflow](https://github.com/dczerwinskipl/nevo-specflow/tree/main/packages/nevo-ui), and this repository is its client: we install a
packed version and build screens with it. [Designing a screen](ui-design.md) has the rules for the screens themselves.

## Who owns what

| Nevo UI | This repository |
| --- | --- |
| look and behaviour of controls: sizes, colours, states, focus, keyboard, touch areas | which control is used, its label and what it does |
| tokens, themes, materials, shadows, fonts | the choice of a token by its meaning |
| shell, navigation frame, workspace, dialogs and how they adapt to the width | the pages, their content and routes |
| texts only as `labels` it is given | all texts, in both languages |
| the Nevo brand (`@nevo/ui/brand`) | the logo and colour of the installation on the login pages |

The installed version decides what exists. Read its types: `node_modules/@nevo/ui/dist/index.d.ts` leads to every component, and the
comments at the properties say what they are for. `dist/theme.css` has all tokens. The documentation and Storybook in nevo-specflow describe
the newest version, which can have more than the installed one, and some of its rules are for the authors of components and not for us.

## Which component

Check the table and the shared components of the application you are changing. The IAM console and the
[booking UI](booking-frontend.md) use the same packed Nevo UI from `web/iam/vendor`.

| You need | Use | Notes |
| --- | --- | --- |
| an action | `Button` | `primary` once, then `secondary`, `ghost` in rows, `destructive` for what cannot be taken back |
| an action with an icon only | `IconButton` | needs a name for a screen reader; a `Tooltip` with the same text helps the rest |
| actions of a row or a page | `OverflowMenu` with `MenuItem` | destructive ones last, after a `MenuSeparator`; the reason for an unavailable one as its `description` or a `MenuNote` |
| navigation inside a text | `Link` | never a `Button` that looks like a link |
| one of up to 8 known options | `Select` | |
| one of many options, or a growing list | `Combobox` | also when the user knows the name and types it |
| one of a list whose length you do not know | `OptionPicker` | takes `Select` or `Combobox` by itself |
| several options | `MultiSelect` | the chosen ones stay visible in the field |
| 2 to 4 views or modes, side by side | `SegmentedControl` | |
| a choice that needs an explanation | `RadioGroup` | |
| something that is on or off at once | `Switch` | a choice that is sent with a form is a `Checkbox` |
| a field | `Field` with `Field.Label` around the control | it connects the label, the description and the error |
| a list of things that open | `InformationList` | in the console through `List` and `Row` |
| facts about one thing | `Entry` in a `Section`, or `DescriptionList` | |
| numbers to compare in columns | `DataTable` | not for a list of things to open |
| parts of one page | `Tabs` | in the console `PageTabs`, which keeps the tab in the address |
| a message about the whole form or page | `Alert` | failures and what blocks the work |
| a remark next to what it is about | `InlineNote` | no box; also for the reason why something is unavailable |
| nothing to show | `EmptyState` | `pane` for a page, `inline` for a section; at most one primary action |
| a state in one word | `Badge` or `StatusIndicator` with a text | |
| waiting | `Skeleton` for content, `Spinner` for a short action | |
| confirmation that something was done | `Toast` | in the console `useNotify`. Never for a failure: it disappears |
| a form or a decision above the page | `Dialog` | in the console `FormDialog`. Footer: cancel, then the main action. Only `DialogBody` scrolls |
| confirming a loss that cannot be undone | `FormDialog` with `danger` when it sends a request, so that a refusal is shown in it; otherwise `AlertDialog` | |
| a short list or a panel on a phone | `Drawer` | `side="bottom"` |
| a page | `AppWorkspace` in `AppShell` | in the console `Page` and `DetailPage` |

The console builds on these components in `admin/shared/page` and `admin/shared/form`. In the booking UI,
start with `shared/page` and `shared/panel` for tabs, lists, panel steps and actions.

Icons come from `Icon`: a name from Nevo UI, or a glyph of `lucide-react` when there is none. One meaning has one icon in the whole
application.

## Styling

- Import `@nevo/ui/styles.css` once. `shared/app.css` does it for both applications; do not add another global stylesheet.
- Text goes through `Typography` with a `variant`. Do not set a font size, weight or line height by hand.
- Colours, radii, shadows and control sizes are tokens, chosen by meaning: `text-content-secondary`, `border-border-subtle`,
  `rounded-control`. No hexadecimal values, no `gray-500`, no `dark:`; the tokens change with the theme.
- **A class of a token that does not exist compiles to nothing**, without an error, and the element takes the look of what is around it.
  When a class seems to have no effect, look for its token in `dist/theme.css`.
- Shadows are used as `shadow-(--shadow-raised)`, not `shadow-raised`, otherwise they stay the ones of one theme.
- Tailwind finds only whole class names in the sources, so do not build them from pieces.
- Join conditional classes with `cn` from `@nevo/ui`. The last one wins, so `!important` is not needed.
- A `className` on a component of Nevo UI is for its place in the layout: margins, width, position in a grid, the space in a row or a
  content area. Other colours, heights, borders or shadows on a control make a second version of it. An exception needs a comment with its
  reason.
- Do not select the inside of a component (`[&_button]`, `data-` attributes, its own class names). It changes without a notice.
- Panels of dialogs, menus and toasts have materials of their own. Do not give them a background or a shadow.

An application may set the few variables that Nevo UI means for it, as `app.css` does with `--spacing-workspace-focused`, the width at which
a page stops growing. A new colour of our own, like the tints of the avatars, is mixed from tokens so that it works in both themes.

The console uses the Nevo brand. The login pages take their logo and colour from the configuration of the installation, so nothing there may
depend on the Nevo colours.

## When something is missing

Go down this list and stop at the first that works:

1. **Use what is there.** Check the properties of the component and the shared parts of the application. A slightly different look in a mock is
   not a reason for another component.
2. **Compose it in the feature** from components and tokens of Nevo UI.
3. **Share it within the application** on the second use if it has no feature-specific rules. Use `admin/shared`
   in the console and `shared` in the booking UI.
4. **Propose a change of Nevo UI** when the component itself is wrong, or when any product would need the same thing: a missing state, a
   problem with the keyboard, a missing variant. Describe the problem, where it is visible and what you suggest. The owner decides, because
   the change is visible in the other products too.

Never copy the source or styles of a component into this repository, patch `node_modules` or the tarball, or add another component library
or a new npm package to get around a gap. A change of Nevo UI is a pull request in nevo-specflow, and it reaches us with a new tarball.

Until then a workaround stays in one place, with a comment that says what it waits for. See the
[console workarounds](../../web/iam/README.md#before-the-console-is-a-package) and the
[booking panel actions](booking-frontend.md#the-bar-of-actions).

## Taking a new version

The tarballs are in `web/iam/vendor`, so a build needs neither nevo-specflow nor a package registry. The file name has the commit it was
packed from. Never point `package.json` to a folder or a link: that works on one computer only.

1. In a clean checkout of nevo-specflow at the commit you want, run `pnpm ui:pack --to <path>/web/iam/vendor`.
2. Update the `file:` dependencies in both `web/iam` and `examples/BookingSystem/NEvo.Booking.Ui`. Run `npm install` in each
   to update both lockfiles before removing unused tarballs.
3. Run `npm run typecheck`, `npm test` and `npm run build` in each project. In `web/iam` also run
   `npm run build:login` and commit the compiled login pages.
4. Compare the screens before and after, as in [Check the rendered screen](ui-design.md#check-the-rendered-screen). A new version can change
   the look without changing a type.
5. Remove the workarounds that are no longer needed.

To try a change of Nevo UI before it is packed, put `NEVO_UI_REPO=<nevo-specflow checkout>` into `web/iam/.env.local` and run `npm run dev`:
the IAM console and login pages then use its sources. The booking Vite server still uses the tarball.

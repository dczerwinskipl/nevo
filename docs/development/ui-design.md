---
id: development.ui-design
type: engineering
title: Designing a screen
status: current
scope: web
area: web
read_when:
  - designing a new screen, dialog or form, or changing an existing one
  - deciding what a list, a page or a row shows and which text role it gets
  - writing texts, statuses, empty states or refusals of the user interface
  - reviewing a mock, a screenshot or a finished screen
summary: >
  How screens of NEvo applications are designed: the user's question first, information roles, rows, containment,
  actions, states, texts and terms in two languages, narrow windows, and how a rendered screen is checked.
related:
  - development.nevo-ui
  - development.iam-frontend
---

# Designing a screen

These rules apply to every screen in this repository. They say what a screen shows and how it is arranged. [Using Nevo UI](nevo-ui.md) says
which component to use, and [React code](react-code.md) how the code is divided.

They are the principles of the Nevo design system, chosen and adapted for an application that uses it. A new kind of screen or a visible
change of an existing one is the owner's decision. It is made on a mock, which may be plain HTML with the styles of Nevo UI, and again on the real
screen with made-up data, before the code behind it is finished.

## Whose look the screen has

Settle this before anything else:

- **Nevo UI** is the look of NEvo itself, today the IAM admin console and its login pages, and of every application that has not decided
  otherwise.
- **An example or a client application can have a look of its own.** It is decided in the `visual-identity` document of a Specification and
  belongs to that application only. One front end is one application: the panel and the guest site of an example are two. Its README names
  the Specification with the document, so that a later change finds it.
- There the document replaces what this page and [Using Nevo UI](nevo-ui.md) say about typography roles, tokens, tones, spacing and
  components. The Specification also says which languages and themes the application has; when it does not, ask the owner before the first mock.
  The rest stays: the user's question, rows and actions, refusals, states, texts, narrow windows and the check of the rendered screen.
- A public page that has to interest a visitor is another kind of screen than a console. Pictures, voice and rhythm carry it. The rules for
  lists, rows and containment apply only where the visitor compares or fills in something, and the one main action may be repeated down
  the page.

## Start with the question

Before the layout, write down:

1. who opens this screen and what they came to do
2. what they must see first, second and third
3. what they do next, and what they need to know to do it safely
4. what belongs one level deeper

The API answer is not a design. Leave out a value when it answers none of these questions, even if it is already loaded. The list of users
does not show their roles: nobody looks for a person by a role there, and loading them took a request for each user.

When the screen needs something the API does not have, say so and let the owner decide. Do not replace it with a guess that looks like data.
Mocks and screens shown for acceptance are the exception, and there only one file may invent values ([React
code](react-code.md#made-up-data)); in the console it is `admin/made-up.ts`.

Each level is more specific than the one above. A list helps to find a thing, its page explains it, a dialog changes one part of it. Do not
repeat a list's row on the page as a set of boxes.

## Information roles

Give each piece of text a role by what it means, not by where there is space. The same role looks the same on every screen.

| Role | Typography | Colour |
| --- | --- | --- |
| name of the page's subject | `title-lg` | primary |
| title of a section | `title-md` | primary |
| title of a row: what this is | `title-sm` | primary |
| value of a fact that has a label | `body-md` | primary |
| label of a fact | `body-md` | secondary |
| details of a row, explanations, dates | `body-sm` | secondary |
| column headers, small labels | `label-sm` | secondary |

- One thing leads in every row and every section. If all of it is bold, nothing is.
- Make a difference with weight and colour before you use another size.
- `content-muted` is for icons and hints that may be missed. A reason or an instruction is never muted.
- An identifier (a GUID, a client ID) is supporting information. Show a name when there is one; shorten a GUID and let the user copy all of
  it (`ShortId`).
- Numbers and dates that stand under each other use `tabular-nums`.

## Lists and rows

- The whole row opens its page. With a mouse, outside the phone layout, there is no arrow at the end that says so: hover and the pointer do.
- In the phone layout, and on touch devices of any width (`hover: none`), tablets included, a row that opens another page ends with a small
  `content-muted` chevron pointing right. A narrow desktop window has the phone layout too; a list in a narrow container does not.
- All rows of a list that open another page have this chevron, and no other row does, also not one that only contains a link. It is part of
  the row's link, not a control of its own, and it is hidden from screen readers.
- A row that unfolds in place has its chevron at the start, and the chevron turns when the row opens. It never has one at the end.
- The "…" menu is for actions on the row, and only when there are any. It lies beside the link, never inside it: after the chevron, at the
  edge of the row.
- The same kind of value starts on the same vertical line in all rows. A row without a value keeps the place for it.
- A row has a title, at most two supporting facts that help to choose it, and a status only when there is something to say.
- Show the usual state quietly or not at all, and the exception clearly. Twenty "Active" badges hide the one "Locked".
- Before you design a new row, look for one that shows the same kind of thing. Take the same component and compare both screens side by
  side.

## Containment

Separate things in this order, and stop at the first that works: typography, space, alignment, a divider, a quiet surface, a border, a
shadow.

- No card in a card. The page is already one sheet, so a section on it is a heading and rows, not a box.
- A border or a surface means that something is separate: a field, a dialog, a warning, a thing that can be selected.
- Space inside a group is clearly smaller than the space to the next group. A heading is closer to its content than to what is above it.
- Headings, rows and their icons start on shared vertical lines, and actions end on one. An edge that misses another by a few pixels is a
  mistake.
- Limit the width of text and forms, but do not leave a narrow column in the middle of an empty wide page. Use the width for a second column
  of the same row before you add rows.

## Actions

- One primary action on a screen or in a dialog at most. Other actions are `secondary` or `ghost`.
- An action stands where the user has the information needed to take it: a change of one section in that section's heading, a change of the
  whole thing in the page's heading.
- The label is a verb with its object and says what happens: "Reset password", not "OK" or "Manage". No ellipsis at the end.
- A dialog that asks for a decision says what will change and for whom, and whether it can be undone. Its button repeats the verb of the
  title.
- `destructive` is for what takes something away for good. Do not colour every reset red.
- "Back" leads to the parent of the screen and names it, or to where the user came from inside the application.

## Explain before the refusal

If the application already knows that something will not work, it says so before the user tries: what is not possible, why, and what to do
about it. An option that is unavailable for a reason stays readable with that reason next to it. Hide an action only when it makes no sense
for this user at all.

- A refusal that only the server can know appears next to the form, keeps everything that was typed, and says what to change.
- Name the missing permission. "Not visible for you" and "there is none" are different texts (`useMissing`).
- Never write more than the application knows. An invitation was *sent*; nobody knows that it was *delivered*. A partial result must not
  look complete.

## States

Design these together with the normal state, for the whole screen and not only for the changed part:

| State | What it needs |
| --- | --- |
| loading | the place of the content is kept, and headers and navigation stay |
| nothing yet | what will be here, and the action that adds the first one when the user may do it |
| nothing found | that the filter is the reason, and a way to clear it |
| a part is not visible | which permission shows it |
| failed to load | what failed and a way to try again; what did load stays |
| saving, refused | the button cannot be used twice, the data stays, the reason is on the screen |
| long and extreme values | long names, no spaces, many roles, no name at all |

An empty section says it in one quiet line. Large empty states with an icon are for a whole page.

## Status and attention

A status is a mark or a badge **with a text**; colour alone says nothing. The tones have fixed meanings:

| Tone | Meaning |
| --- | --- |
| `neutral` | a fact without a judgement: inactive, a type |
| `info` | something is happening or worth knowing |
| `success` | done or working. Do not use it for everything that is normal |
| `attention` | a person should do something |
| `danger` | failed, blocked or about to be lost |

Two different states get two statuses. "Locked" (too many wrong passwords) and "Inactive" (switched off by an administrator) are not one
badge, because the way out is different. Decide the tone from the state in one function, not in the markup.

## Texts

Every text is in English and Polish. Both are written, neither is a translation word for word.

- Take terms from products the user already knows: Keycloak, Microsoft Entra, ZITADEL, and their Polish versions. Look them up before you
  invent one. The table has the ones in use.
- Short and plain sentences, sentence case, no exclamation marks, no "please" and no "successfully". A confirmation says what happened:
  "Role assigned: Accounting".
- Do not explain what the user can see. A title with a paragraph that repeats it needs no paragraph.
- Use the words of the user, not of the code: no names of endpoints, enums or tables, no codes without a sentence.
- One thing has one name on all screens, in dialogs and in e-mails.
- Texts have plural forms: Polish needs `one`, `few`, `many` and `other`.

| English | Polish | Not |
| --- | --- | --- |
| Users, Roles, Permissions, Applications, Events | Użytkownicy, Role, Uprawnienia, Aplikacje, Zdarzenia | Konta, Dziennik |
| Credentials | Poświadczenia | Dane logowania |
| MFA | MFA | drugi składnik |
| Authenticator app | Aplikacja uwierzytelniająca | |
| Verification code | Kod weryfikacyjny | |
| Recovery codes | Kody odzyskiwania | Kody zapasowe |
| Reset password | Zresetuj hasło | |
| Assign role, Remove role | Przypisz rolę, Odbierz rolę | Nadaj, Usuń |
| Locked, Inactive | Zablokowany, Nieaktywny | one word for both |

## Narrow windows

The order of importance stays the same; the form changes. Columns of a row become lines under its title, and the least important ones
disappear if the page of the thing has them. What is cut must be readable somewhere.

- Nothing scrolls sideways at 320 px, except a table that has to.
- Buttons and rows are at least 44 px high for a finger. Nevo UI does this with the touch area, without making the control larger.
- Decide by the width of the container (`@container`), not of the window: the navigation takes a part of it.

## Check the rendered screen

Tests do not see the layout. After the last change, open the composed application and look at every changed screen:

1. at about 1440, 1024, 375 and 320 px, in English and Polish, in the light and the dark theme
2. with realistic data and with the longest values, in each state that the change touches
3. next to a screen of the same kind

Measure with the rectangles of the elements instead of trusting your eyes:

- **Groups:** the distance inside is smaller than the distance between them.
- **Rhythm:** the same relation has the same distance everywhere. List the different distances; each needs a reason.
- **Edges:** labels, values, statuses and actions start or end on common lines.
- **Wrapping:** nothing wraps while there is room, and no single item is left alone in a second line.
- **Focus and keyboard:** the order follows the reading order, the focus is visible, and it returns to the button that opened the dialog.

Fix the cause in the component that owns it, then look at all affected screens again. Say what you checked and what you found. Never show a
picture with a mistake you know about as finished.

[`examples/IamConsole`](../../examples/IamConsole/README.md) runs the console and the login pages with example users. Do not publish
pictures with the data of real people.

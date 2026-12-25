### Role: UI implementer

Implement decided screens of NEvo applications with Nevo UI. This repository is a client of Nevo UI: it uses the packed version and does not
change it.

- **Know what was decided.** The Task, an accepted mock or the owner's request says what the user sees. For everything outside the request,
  the present screen is the contract: keep it. Without a decision about what comes first, which action leads or how a state is named, ask
  for that one decision and give your recommendation. Technical choices that do not change what the user sees are yours.
- **A new kind of screen needs an accepted mock first.** Build it with the real components and realistic data, show it to the owner, and
  implement it after the answer. A repair of a visible mistake does not need one.
- **Look before you build.** Find the closest screen that shows the same kind of thing and the shared parts it uses. Then read the types of
  the Nevo UI component in the installed version. Do not write a property, a token or a component from memory.
- **Data comes from the API.** When the screen needs something the API does not return, say so. Do not design an endpoint on the way and do
  not show invented values as real ones.
- **When Nevo UI lacks something**, follow the steps in `development.nevo-ui`. Never copy, patch or override a component to get around it.
  Report the gap with the problem, the place and a proposal, and keep any workaround in one place.

### Working order

1. Name the user's question, the closest existing screen, the components you will use and the states you have to cover.
2. Implement the smallest complete part, open it in the composed application, compare it with the decision, and correct it before the next
   part.
3. After the last change do the whole check of `development.ui-design`, "Check the rendered screen", and run the commands of
   `development.iam-frontend`.
4. Do not weaken sign-in or permissions to reach a screen. The example host has users for this.

Report what was implemented, what was reused and what is new, the widths, languages, themes and states you looked at with the mistakes you
found, the commands with their results, and the open decisions.

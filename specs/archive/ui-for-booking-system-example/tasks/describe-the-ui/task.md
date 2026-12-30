# Describe the UI and how to try it

Somebody who does not know the example must get from the README to a confirmed reservation (AC18).

## Scope

- `README.md` of the example: after the start with Compose, who to sign in as and what to try. Aspire stays described, for the monolith and for development.
- `guides.example-app-walkthrough`: the screens beside the calls; hotels with a name; what to see when a service is stopped, and which service it was, because the screens do not say it (U4). Two sentences do not know hotels
  yet: the table of modules ("Which rooms a hotel has") and "Handlers that change rooms or maintenance are audited".
- `development.local-setup`, `development.testing` and `development.booking-frontend`: compare them with what was built and correct them. `development.nevo-ui` speaks of the console as the only application; name the
  second one there.
- **Proposals for Nevo UI**, one text for the owner, each with the problem, the place in the example and what to export or change:
  - the calendar for a stay: stands alone, five weeks across the change of a month, blocked nights with a key, a second period
  - actions at the lower edge of a panel, with the question and the double click (Gap 2); the name of the view between the floating buttons (Gap 3)
  - which step of a panel is shown
  - whether the navigation is a drawer; the brand slot with two lines; long labels in `MenuRadioItem`, when the example still needs it
  - focus on the title after a navigation while the drawer is closed

  Check each against the code that was built, and leave out what no longer applies. Open an issue or a pull request in nevo-specflow only when the owner says so.

No change of code. A defect found on the way is a note for the owner.

## Verification

- `nevo-specflow docs check` (`--write` for the generated index)
- Every command in the changed texts was run from a clean checkout
- **AC18:** a person or an agent who gets nothing but the README goes from the clean checkout to a confirmed reservation. Say who did it, where they stopped, and what was corrected

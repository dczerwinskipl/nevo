# Describe the UI and how to try it

Somebody who does not know the example must get from the README to a confirmed reservation (AC18).

## Scope

- `README.md` of the example: what it is now, the start with Compose first, then who to sign in as and what to try. Aspire stays described, for the monolith and for development.
- `guides.example-app-walkthrough`: the screens beside the calls; hotels with a name; what to see when a service is stopped, and which service it was, because the screens do not say it (U4).
- `development.local-setup`, `development.testing` and `docs/development/booking-frontend.md`: compare them with what was built and correct them. `development.ui-design` and `development.nevo-ui` speak of
  the console as the only application; name the second one there.
- **The proposal for Nevo UI:** the calendar for a stay works now. Write the text of the proposal: what is missing in Nevo UI, what the example built, and what to export (a range calendar that can stand alone, one or two
  months by the width of its container, blocked days with a visible reason, closing with the second day). Give it to the owner. Open an issue or a pull request in nevo-specflow only when the owner says so.

No change of code. A defect found on the way is a note for the owner.

## Verification

- `nevo-specflow docs check` (`--write` for the generated index)
- Every command in the changed texts was run from a clean checkout
- **AC18:** a person or an agent who gets nothing but the README goes from the clean checkout to a confirmed reservation. Say who did it, where they stopped, and what was corrected.

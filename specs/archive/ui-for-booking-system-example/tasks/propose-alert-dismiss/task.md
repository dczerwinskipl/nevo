# Propose an Alert that can be closed in Nevo UI

`Alert` of Nevo UI cannot be closed by the user. Its `actions` go under the text in a narrow alert, so a cross for the corner cannot be one of them. The booking UI puts an `IconButton` into the corner itself, with a distance of its
own (`examples/BookingSystem/web/shared/panel/FailureList.tsx`).

As the owner decided for the place of short messages on 2026-12-29 (`propose-toast-placement`), this Task opens **one issue** in the repository `nevo-specflow`, where Nevo UI is made. **Approving this Task allows this one
issue.** The change of Nevo UI, a new package and removing the workaround are not part of it.

## Scope

- **Check first** that it still applies: the packed Nevo UI in `web/iam/vendor`, the present `Alert` in `nevo-specflow`, and whether an issue about it is there already. When the setting exists, open nothing and say what has to be
  updated here. When there is an issue, use that one.
- **The proposal** as a document of this Task, in English, short, in the form of `toast-placement-proposal.md`: the problem, where it is seen, what is suggested. Suggested are `onDismiss` and `dismissLabel` on `Alert`, as
  `ToastClose` has its label; without them an alert looks as today. What it must respect:
  - the cross stays in the corner in a narrow alert, and a long title does not run under it
  - several alerts under each other have the same button, so a screen reader has to hear which one it closes
  - where the focus goes after closing is for the application to decide
- **The issue** with this text. Nothing in it but the technical matter: no names of people, no addresses, no paths of a computer.
- **The comment** in `FailureList.tsx` names the issue as what the workaround waits for, as `development.nevo-ui` asks. The code itself does not change.

**Not in this Task:** other proposals for Nevo UI.

## Verification

- The issue is open, or the one that was there is named, and its address is in the comment and in the report
- The text read once more before it is sent: every statement about Nevo UI checked in its code, and nothing private in it
- In `examples/BookingSystem/web`: `npm run typecheck`
- Without access to the repository or to `gh`, ask the owner in the Session. Do not report the Task as done with the text alone

# Propose a place for short messages in Nevo UI

`ToastViewport` of Nevo UI always stands at the bottom right and has no setting for its place. In an application whose panels have their actions at the bottom, a short message covers these buttons for about 5 seconds. The booking
UI moves it with classes of its own (`className="bottom-auto top-14"` in `examples/BookingSystem/web/shared/notify.tsx`).

The owner decided on 2026-12-29: this Task opens **one issue** in the repository `nevo-specflow`, where Nevo UI is made. The change of Nevo UI, a new package and removing the workaround are not part of it.

## Scope

- **Check first** that it still applies: the packed Nevo UI in `web/iam/vendor`, the present `ToastViewport` in `nevo-specflow`, and whether an issue about it is there already. When the setting exists, open nothing and say what
  has to be updated here. When there is an issue, use that one.
- **The proposal** as a document of this Task, in English, short: the problem, where it is seen, what is suggested. Suggested is a setting for the place (for example bottom end, top end, top centre), or a distance to the edge
  that the application gives; the present place stays the default, so nothing changes for the IAM console. It also says what the place must respect: the header, the space of the system bar on a phone, and 320 px.
- **The issue** with this text. Nothing in it but the technical matter: no names of people, no addresses, no paths of a computer.
- **The comment** in `shared/notify.tsx` names the issue as what the workaround waits for, as `development.nevo-ui` asks. The code itself does not change.

**Not in this Task:** the other proposals in `nevo-ui-proposals.md` of `describe-the-ui`. The owner allowed only this issue.

## Verification

- The issue is open and its address is in the comment and in the report
- The text read once more before it is sent: every statement about Nevo UI checked in its code, and nothing private in it
- In `examples/BookingSystem/web`: `npm run typecheck`
- Without access to the repository or to `gh`, ask the owner in the Session. Do not report the Task as done with the text alone

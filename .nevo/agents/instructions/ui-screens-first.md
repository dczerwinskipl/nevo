### Screens first, on made-up data

A screen Task has two steps with the owner's acceptance between them.

**1. The screens.** Build the target screens in the real application, with its routes, navigation and components, on made-up data. The owner judges
them before the code around them is finished, so a correction is still cheap.

- Follow the accepted mockup for content, order and behaviour, and the real components for the look. Where the two disagree, take the component and
  say so. With a visual identity of its own, the mockup and that document decide the look too.
- Put the made-up data where `development.react-code` says ("Made-up data"), in the shape the screen will get. Cover the usual case, none, many, very
  long, refused and failed.
- The way through the screens works: the user can open, choose, fill in, see a refusal and come back. Nothing is sent.
- Put the files in their final slices from the start, but write no saves, caches or tests yet for something that may change.
- Check the screens with "Check the rendered screen". Then show pictures of the running application in your answer: every screen at 1440 and 375 px, the states that
  matter, and one in the dark theme when there is one. Use `publish_artifact` when it is there. Under each picture one sentence: what to look at, or what differs from the
  mock and why. Never a picture with the data of real people.
- Write down what you ask the owner to accept, in a UX document of the Task (`specs documents add … --task <task-id> --type ux --path ux.md`), with the
  sections "Screens to accept" (each screen and how to open it) and "Differences from the mockup" (what and why, or "None"). When you published the
  pictures, hand them over as mockup documents of the Task too. The reviewer has only this, not the conversation.
- Then finish the step. The owner accepts or sends it back with remarks.

**2. The full implementation.** The accepted screens are now the contract; a visible change needs the owner again.

- Replace the made-up data with the API that exists today, and delete what you replaced. What waits for a new API stays in its one
  file; name the Task that connects it in the report. Never let invented data reach a user as real.
- Finish the behaviour: saves, refusals, rights, loading, what happens to a draft when the page changes.
- Then go through "Review of the structure" of `development.react-code` as if the code was somebody else's, and correct it. Code from the first step
  that was only good enough for a picture does not stay.
- Tests for rules, refusals and saves. Run all checks and look at the screens again.

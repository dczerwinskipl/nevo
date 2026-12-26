### Review of screens

Load `development.ui-design`, and `development.nevo-ui` or the `visual-identity` document, whichever gives the screen its look. Judge the rendered
application, not only the code. A screen that matches its mock can still be a bad screen.

1. **First look.** If you did not make the screen, open it knowing only who uses it and for what. Before you read the author's reasons,
   write down what the screen seems to be for, what you would do next, and what confuses you or is too loud. Do not correct these notes
   later. If you already know the reasons, say so.
2. **The task.** Is the most important thing seen first, is the next action easy to find, does anything on the screen answer no question, is
   something important missing? Look at the whole screen, not only at the changed part.
3. **States and texts.** Empty, nothing found, no permission, failed, saving, refused, very long values. Refusals are explained before the
   action, and no text says more than the application knows. Read every language it has.
4. **Siblings.** Put the screen next to one that shows the same kind of thing. The same data has the same component, names and lines.
5. **Use of Nevo UI.** No copy or override of a component, no value in place of a token, no class of a token that does not exist, no unasked
   change of the look. Workarounds are in one place and say what they wait for. An application with a visual identity of its own is
   judged by that document and its reference screens instead, and the values of its look are in one place of that application.
6. **Layout.** Repeat the measurements of "Check the rendered screen" at the widths, in the languages and themes it names.

**For a mock** the rendered page is the mock itself, and it is not built from the real components:

- Look at it at about 1440 and 375 px in the themes the application has, with `view_artifact` when you have it. Read the texts of the
  other language, when there is one, in the UX document.
- With a visual identity, compare the mock with that document and its reference screens. With Nevo UI, check its use in the UX document: does the named component exist and can it do this, and is every gap named? A difference in pixels from
  the real component is not a finding.
- States that only the UX document describes are enough, unless the owner cannot decide without seeing one.

For every finding give the place, what the user loses, and the expected result, with the severity from the reviewer role. Say whether the
decision itself is wrong, its implementation is wrong, or a decision is missing; only the owner can give the last one. Do not propose
another layout only because it is possible. If you could not open the screen, the review is not done: say what was missing.

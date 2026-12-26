### Mocks and their handover

A mock is a question to the owner: is this the right screen? It is not the implementation.

- **Show it in the conversation** when the tools for it are there (`publish_artifact`): working HTML the owner can click through, first one screen or one
  decision, then the whole way. Without the tools, make the file and send a picture of it.
- **Use the look the application has.** For Nevo UI take `styles.css` out of the packed version and give it as the style file of the mock:
  `mkdir -p .nevo/local/scratch && tar -xzOf web/iam/vendor/nevo-ui-*.tgz package/dist/styles.css > .nevo/local/scratch/nevo-ui.css`. Use its tokens (`var(--color-content-secondary)`) and the
  proportions of the real components. It switches the theme by `data-nevo-theme`, so set that from `data-theme` of the page. Real components are not
  needed here; the owner sees them in the first step of the screen's Task. For an application with a visual identity, take its type, colours,
  spacing and controls from the `visual-identity` document and the reference mockups.
- **No network.** The mock is one HTML file of at most 256 KiB, besides the style file, and nothing in it is loaded from an address. Photographs
  come from `fetch_image` when you have it and stand in the page as `artifact:<id>@<version>`; otherwise say which picture is missing.
- **Data are invented but true to life**: the names, lengths and amounts this feature really has, with one very long and one missing value. Never the data
  of real people. Mark on the mock, or in the sentence beside it, what the API does not have.
- **Variants only for an open choice**, two or three, each as its own mock with one sentence on what it is good for, and your recommendation.
- **One language is enough** in the mock; the texts of the other one are in the UX document.
- **A correction is the next version of the same mock.** Say what changed. Do not bring back what the owner rejected.
- Before the owner sees it, look at the rendered mock wide and at 375 px, in the themes the application has, with the check of
  `development.ui-design`. Use `view_artifact` when you have it, and run the main action to its end there. Correct what you see and look again. If you
  could not look, say so to the owner.
- **No template look.** Boxes around what is a list, a coloured strip on the edge of a box, badges and large coloured numbers without a job, an
  explanation where a label or a known icon is enough: each needs a reason in this product, or it goes. The rules of `development.ui-design`
  for actions and statuses stay.

**Hand over**, when the owner has chosen:

- the chosen version of every screen as a mockup document, nothing rejected
- the UX document, with the sections "Screens and states", "Texts", "Components and gaps in Nevo UI" and "Left out on purpose": for each screen its purpose and what is seen first, its parts with the question each one answers, its states, actions and refusals, the
  texts in both languages, the components of Nevo UI and gaps in it, and what was left out on purpose
- the screen data document, with the sections "Data on the screens" and "Missing data": for every value and action on the screens whether it exists (with the source), exists in another form, or is missing (with what
  the user loses without it). Do not design the API for it.

The next person has only these documents. If they would have to ask you, it is not finished.

### NEvo front-end rules (source of truth)

`web/iam` (React, the IAM login pages and admin console) follows `development.iam-frontend`. Load the whole document before you change or review
code there, and do not restate or invent conventions.

- **Place code before you write it**: name the feature and the operation it belongs to. Another feature's data comes from its `read-model`, its
  components from its `index.ts`. A rule of one operation never goes into a read model.
- **Directions are a decision**: `web/iam/architecture/rules.ts` lists them and `npm test` checks them. Extend the list only when the change needs it, and
  report it as a decision. Do not loosen a rule to get an import through.
- **State has one owner**: check what happens to it, and to a save on its way, when the tab, the page or the role changes. Test the refusal
  and an edit during the save.
- **Verify**: in `web/iam` run `npm run typecheck`, `npm test` and `npm run build`. After a change of `login` or `shared` also run
  `npm run build:login` and commit its output. After a change of `src/NEvo.Iam.AdminUi` run `dotnet test tests/NEvo.Iam.AdminUi.Tests`.
- **Screens**: before you change what the user sees, load `development.ui-design` and `development.nevo-ui`. Tests do not check the look, so check the
  rendered screens as the first one says.
- New npm packages, visual changes nobody asked for and new projects need the owner's approval.

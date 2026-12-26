### NEvo front-end rules (source of truth)

Every front end follows `development.react-code`; `web/iam` (the IAM login pages and admin console) also `development.iam-frontend`. Load the whole
documents before you change or review code there, and do not restate or invent conventions. A new front end takes over the structure and the
architecture test of `web/iam`.

- **Place code before you write it**: name the feature and the operation it belongs to. Another feature's data comes from its `read-model`, its
  components from its `index.ts`. A rule of one operation never goes into a read model.
- **Directions are a decision**: `web/iam/architecture/rules.ts` lists them and `npm test` checks them. Extend the list only when the change needs it, and
  report it as a decision. Do not loosen a rule to get an import through.
- **Cohesion before size**: a hook, a component and a file have one reason to change. Behaviour with requests or connected state is in a hook of
  its operation, not in the component. A hook that collects unrelated things of a page is as wrong as no hook. In a review such a mix in new or changed
  code is `blocking`; name the parts and where each belongs.
- **State has one owner**: check what happens to it, and to a save on its way, when the tab, the page or the role changes. Test the refusal
  and an edit during the save.
- **Verify**: run the commands of the front end you changed. In `web/iam` they are `npm run typecheck`, `npm test` and `npm run build`. After a change of `login` or `shared` also run
  `npm run build:login` and commit its output. After a change of `src/NEvo.Iam.AdminUi` run `dotnet test tests/NEvo.Iam.AdminUi.Tests`.
- **Screens**: before you change what the user sees, load `development.ui-design`, and `development.nevo-ui` or the `visual-identity`
  document of the application. Tests do not check the look, so check the
  rendered screens as the first one says.
- New npm packages, visual changes nobody asked for and new projects need the owner's approval.

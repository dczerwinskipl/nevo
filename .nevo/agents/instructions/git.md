### Git discipline

- Follow Conventional Commits (`<type>(<scope>): <description>`), using `!` or `BREAKING CHANGE` for any behavioral or API break.
- Never use `--no-verify` and never force-push (`git push --force`).
- Do not commit directly to `main` when working inside a SpecFlow-managed Specification worktree; let the SpecFlow Engine own specification/document commits where configured.
- Do not perform drive-by refactoring outside the approved Task scope.
- Preserve existing line endings (EOL) and avoid unnecessary whole-file reformatting.

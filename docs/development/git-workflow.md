---
id: development.git-workflow
type: engineering
title: Git workflow
status: current
read_when:
  - creating a branch
  - preparing a pull request
  - using the specs CLI
  - starting a new task
summary: >
  Branch naming, PR strategy, merge model, and specs CLI integration for branch lifecycle.
related:
  - development.commit-conventions
  - development.pull-requests
---

# Git workflow

## Branch model

```
main
  ← pull request
  ← short-lived feature branch
```

No GitFlow. No long-lived release branches until a release strategy is formally specified.

## Branch naming

Specifications managed by Nevo SpecFlow use managed Git worktrees with branch pattern:

```text
feature/{key}-{slug}
```

Integrating into `main`, which is protected from direct Engine commits.

## Branch lifecycle via Nevo SpecFlow

```bash
nevo-specflow specs create ...                 # create a Specification in a managed worktree
nevo-specflow specs list                       # list canonical Specifications
nevo-specflow specs close <spec-id> --archive-only --preview
nevo-specflow specs close <spec-id> --archive-only --yes
```

When merging through GitHub pull requests with squash merge, archive the Specification on
its feature branch with `--archive-only` before merging the PR, then pull `main`.

## Pull requests

All non-trivial changes go through a pull request. See [Pull requests](pull-requests.md).

## Merge strategy

Squash merge into `main`. The PR title becomes the commit message — it must follow
Conventional Commits format ([Commit conventions](commit-conventions.md)).

Do not rewrite local checkpoint commits on a feature branch. The squash handles cleanup.

## History

Commits before adoption of Conventional Commits (prior to this bootstrap) use plain
imperative titles. This is expected and acceptable. The convention applies from this
point forward.

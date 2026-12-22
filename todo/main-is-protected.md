---
id: main-is-protected
title: main takes only changes that passed CI
status: blocked
priority: 1
area: ci
files: [.github/workflows/dependabot-merge.yml, CONTRIBUTING.md]
depends: []
added: 2026-12-22
---

Blocked: a repository setting only the owner can change (Settings, Rules, a ruleset on `main`).

`dependabot-merge.yml` says "main has no branch protection". CONTRIBUTING says CI must be green, but
nothing stops a push or a merge of a red pull request.

Do: add a ruleset on `main` that requires the CI jobs (windows, linux-pure, macos-pure, macos-app,
macos-universal, site, perf, desktop) and forbids force pushes. Then simplify
`dependabot-merge.yml`: GitHub's own auto-merge becomes safe, and its comment about protection goes.

Done when: a pull request with a failing job cannot be merged, and the workflow's comment is true.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

---
id: pages-waits-for-the-site-tests
title: The site is published only after its tests pass
status: open
priority: 3
area: site
files: [.github/workflows/pages.yml, .github/workflows/ci.yml]
depends: []
added: 2026-12-22
---

`pages.yml` runs on a push to `main` beside CI and publishes after the three Python checkers only.
The unit tests, the node test and the browser and accessibility tests (CI's site job) do not gate it.

Do: run the same steps as CI's site job before `configure-pages`, or publish from a `workflow_run`
of a green CI.

Done when: a failing browser test stops the deploy.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

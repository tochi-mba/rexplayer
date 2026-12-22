---
id: display-lanes-run-somewhere
title: The high-DPI, high-contrast and right-to-left scenes are run by something
status: open
priority: 3
area: ci
files: [.github/workflows/ci.yml, tests/screenshot-scenes.json, docs/testing.md]
depends: []
added: 2026-12-22
---

Eleven screenshot scenes need a desktop no CI job has (150 % scaling, Windows high contrast, a
right-to-left language). Their tests now skip by name, and CI prints how many scenes nothing proves.

Do: either add jobs that set the desktop up (scaling and contrast can be set by registry and a
sign-out on a self-hosted runner; hosted runners may not allow it), or mark the rows these scenes
prove as proved by hand with a try-out card and a recorded run.

Done when: each of the eleven scenes is run by a job or named on a card that has passed.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: the card `window-at-high-dpi-and-high-contrast` covers them by hand.
- Implementer note: add any other docs found while building.

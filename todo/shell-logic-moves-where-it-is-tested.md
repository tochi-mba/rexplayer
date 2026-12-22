---
id: shell-logic-moves-where-it-is-tested
title: Decisions in the two windows move into AppCore, where every line is tested
status: open
priority: 3
area: architecture
files: [src/Rex.Media.App/MainWindow.Metadata.cs, src/Rex.Media.App.Mac/MainWindow.Updates.cs, tests/coverage-required.txt]
depends: []
added: 2026-12-22
---

Rule 5 covers the portable projects: about 55 % of the lines under `src`. The rest is the two windows
(`Rex.Media.App`, `Rex.Media.App.Mac`) and the adapters, and the windows hold real decisions: which
lookup to make, when to check for updates, what to do with a reply. The audit found two faults
there that a pure test would have caught (an unescaped trailer link, an unpinned update host).

Do: file by file, largest first, move what decides into `Rex.Media.AppCore` behind a small
interface, with tests, leaving the window to draw and forward. Split this task per file as you go.

Done when: no window file makes a network request or a decision about one outside AppCore.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

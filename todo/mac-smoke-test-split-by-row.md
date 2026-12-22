---
id: mac-smoke-test-split-by-row
title: Each Mac capability row has its own proof, read from the test side
status: open
priority: 2
area: tests
files: [tests/Rex.Media.Tests/AppCore/MacAppSmokeTests.cs, tests/Rex.Media.Tests/Repository/CapabilityMatrixTests.cs]
depends: []
added: 2026-12-22
---

`TheMacAppComesUpPlaysAVideoAndQuitsWhenAScriptAsks` carries 49 `[Capability]` claims
(`KnownOverClaims` allows it). Ten rows are verified on macOS by it alone: PB-12, VID-03, VID-04,
VID-27, UI-04, UI-05, UI-09, UI-14, UI-16, A11Y-01. Several proofs are the app's own hooks answering
`Ok == true`, so the product marks its own work.

Do: one test per row (they can share one launched app through a fixture), each asserting what a
person would see: the UI tree, files on disk, samples played. Lower `KnownOverClaims` as rows move.

Done when: no test claims more than five rows and `KnownOverClaims` is gone.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

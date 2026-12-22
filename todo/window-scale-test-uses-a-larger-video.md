---
id: window-scale-test-uses-a-larger-video
title: The window-size test fails when the scale commands do nothing
status: open
priority: 2
area: tests
files: [tests/Rex.Media.App.Tests/AppWindowTests.cs, scripts/make-fixtures.ps1, docs/fixtures.md]
depends: []
added: 2026-12-22
---

`TheWindowSizesItselfToTheVideo` plays a 128x72 fixture. At 50 %, 100 % and 200 % the wanted window is
below the smallest window Windows allows, so all three are clamped to the same size and the test
passes even if the commands change nothing (VID-04).

Do: add a fixture large enough that the three sizes differ on CI's desktop (640x360 does), described
in `docs/fixtures.md`, and assert each step is larger than the last by the expected ratio.

Done when: making `ScaleDouble` a no-op fails the test.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

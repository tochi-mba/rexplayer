---
id: mac-library-screenshots-have-hashes
title: The Mac library screenshots are compared with approved hashes
status: open
priority: 2
area: ui
files: [tests/mac-library-screenshots.sha256, tests/Rex.Media.Tests/AppCore/MacAppLibraryFailureTests.cs, tests/Rex.Media.Tests/Repository/MacScreenshotBaselineTests.cs]
depends: []
added: 2026-12-22
---

`tests/mac-library-screenshots.sha256` holds no hashes, so the five Mac library shots (empty,
populated, minimum-width, searched, no-matches) are only checked to be PNG files.
`MacScreenshotBaselineTests` skips by name while any is missing.

Do: on the macOS CI lane, look at the five captures, and commit the hashes of the good ones.

Done when: `MacScreenshotBaselineTests` passes instead of skipping.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

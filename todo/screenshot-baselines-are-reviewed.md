---
id: screenshot-baselines-are-reviewed
title: Screenshot scenes are compared with baselines a person approved
status: open
priority: 2
area: ui
files: [tests/screenshot-scenes.json, tests/Rex.Media.App.Tests/Screenshots.cs, docs/testing.md]
depends: []
added: 2026-12-22
---

142 of the 155 scenes in `tests/screenshot-scenes.json` have `"baseline":"unreviewed"`: CI captures
them and compares them with nothing. A layout that breaks stays green.

Do: in batches by screen, look at each capture in the screenshots artifact's review gallery, commit
the good ones under `tests/screenshot-baselines/ci-windows` and set the scene's baseline. File a task
for each capture that looks wrong, do not approve it.

Done when: no scene is `unreviewed`, or each remaining one names the task that explains why.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: a person looks at each capture; the review gallery is the tool.
- Implementer note: add any other docs found while building.

---
id: recovery-release-ships-the-mac
title: The recovery release publishes every platform or none
status: open
priority: 2
area: release
files: [.github/workflows/release.yml, .github/workflows/ci.yml]
depends: []
added: 2026-12-22
---

`release.yml` (the path used when CI's publish step failed) builds and publishes Windows only: no
Mac zips, and no `rexplayer-Setup.exe` copy the site links to. Rule 8 says one version ships for
every platform. It now refuses a commit CI has not passed, but still publishes half a release.

Do: instead of rebuilding, download the `packages` and Mac artifacts of the CI run that passed on
that commit (`gh run download`) and publish them with the same `gh release create` line CI uses.

Done when: a recovery release has the same asset list as a normal one.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

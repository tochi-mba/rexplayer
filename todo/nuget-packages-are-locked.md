---
id: nuget-packages-are-locked
title: Package restores are locked to the hashes that were reviewed
status: open
priority: 3
area: release
files: [Directory.Packages.props, NuGet.config, .github/dependabot.yml]
depends: []
added: 2026-12-22
---

Versions are exact and central, but there are no lock files: a restore trusts whatever the feed
serves for that version, and a transitive package can change without a diff.

Do: `RestorePackagesWithLockFile` with `--locked-mode` in CI, lock files committed, and check that
Dependabot updates them. Mind the projects that build per platform (the Mac app, the Windows app):
each needs a lock that restores on its own runner.

Done when: CI fails on a restore that differs from the committed lock.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: a line in ADR-0002's amendments.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

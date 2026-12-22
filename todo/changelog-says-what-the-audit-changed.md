---
id: changelog-says-what-the-audit-changed
title: The next version's changelog says what the December audit changed for users
status: open
priority: 2
area: docs
files: [CHANGELOG.md, Directory.Build.props]
depends: []
added: 2026-12-22
---

The changelog's newest heading must be the build version, so changes made between versions have
nowhere to go until the next one. These reached `main` with no entry and belong in it:

- Updates are taken only from this repository's releases on every platform.
- The installer, the zip and the Mac app carry third-party licence notices; the Windows install no
  longer carries other platforms' speech libraries (about 15 MB smaller).
- Damaged or hostile files that could hang or exhaust memory are refused: Vorbis, GIF, ID3, MP4,
  Matroska, AVI, AU, MPEG audio, FLAC and four subtitle formats.
- A speech model download stops at its stated size.

Do: add them under Fixed and Changed when the version is next raised.

Done when: the heading for the next version carries them.

## Docs & ADRs to update

- `CHANGELOG.md`: this task is the entry.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

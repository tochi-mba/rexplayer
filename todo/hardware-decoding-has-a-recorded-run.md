---
id: hardware-decoding-has-a-recorded-run
title: Hardware decoding on Windows is verified by a recorded run
status: open
priority: 2
area: video
files: [docs/capability-matrix.json, docs/hardware-runs/README.md, tests/Rex.Media.Windows.Tests/HardwareDecodeTests.cs]
depends: []
added: 2026-12-22
---

VID-01 is `built` on Windows: its only proof, `PicturesDecodedOnTheCardAreDrawnAsTheSoftwareDecoderDrawsThem`,
skips on CI's runners, which have no graphics card.

Do: run `./dev.ps1 adapters` on a PC with a graphics card, see that test pass (not skip), and record
the run in `docs/hardware-runs/` naming VID-01, the card and the driver. Then set the row to
`verified-hardware`.

Done when: `HardwareVerifiedRowsHaveARecordedRun` passes with VID-01 marked `verified-hardware`.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: VID-01 on Windows becomes verified-hardware.
- `docs/adr/`: none expected.
- `tryout/`: the card `hardware-decoding-on-windows` is this run.
- Implementer note: add any other docs found while building.

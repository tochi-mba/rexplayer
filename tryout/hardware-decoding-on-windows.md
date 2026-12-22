---
id: hardware-decoding-on-windows
title: H.264 and HEVC decode on the graphics card and look as software decoding does
status: untested
priority: 1
area: video
gear: [windows-pc, graphics-card]
session: windows-desk
todos: [hardware-decoding-has-a-recorded-run]
added: 2026-12-22
last_tested: ""
---

## Setup

- A Windows PC with a graphics card of its own or modern built-in graphics, drivers up to date.
- A checkout of the repository with the .NET SDK, and one long H.264 film and one HEVC film of your own.

## Steps to try

1. Run `./dev.ps1 build`, then `./dev.ps1 adapters`, and find `PicturesDecodedOnTheCardAreDrawnAsTheSoftwareDecoderDrawsThem` in the output.
2. Play the H.264 film in rexplayer and turn on **Statistics over the picture** (Ctrl+Shift+I).
3. Seek a dozen times, quickly, forwards and back.
4. Do the same with the HEVC film.
5. Record the run in `docs/hardware-runs/` (the card, the driver version, the date, VID-01).

## What good looks like

- The adapter test passes: it is not listed as skipped.
- The statistics say the picture is decoded on the graphics card, no frames are dropped in steady playback, and processor use is low.
- Colours match a snapshot of the same moment (`rexplay snapshot <file> --at <time> --out shot.png`).

## Edge cases to poke

- Turn graphics card decoding off in Preferences and play again: it falls back to software and says why in the statistics.
- Play a 10-bit HEVC film: it plays, or falls back and says so, never a green or black picture.
- Unplug and replug a second display while it plays.

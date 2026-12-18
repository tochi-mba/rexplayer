---
id: tv-live-transcode-fallback
title: Add optional audio/video remux or transcode fallback for legacy Fire OS decoders
status: open
priority: 2
area: tv
files: [src/Rex.Media.AppCore/Remote/RemoteRouter.cs]
depends: []
added: 2026-12-18
---
Direct byte-range HTTP streaming works for MP4/H.264/AAC/MP3/FLAC on Fire TV Media3
ExoPlayer, while legacy AVI/WMV or AC-3/DTS tracks on older Fire OS sticks may need
an optional on-the-fly container/audio fallback exposed through `RemoteRouter`.

## Docs & ADRs to update

- Capability matrix: update `CAST-04` details in `docs/capability-matrix.json`.
- Architecture Decision Record: add ADR if adding an out-of-process or software stream-out encoder.
- Release notes & try-out cards: add edge-case codec checks to `tryout/fire-tv-pair-and-mirror.md`.

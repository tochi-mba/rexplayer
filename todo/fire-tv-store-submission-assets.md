---
id: fire-tv-store-submission-assets
title: Prepare Amazon Appstore icons, screenshots, and release signing config for Fire TV
status: open
priority: 2
area: tv
files: [apps/firetv/app/src/main/AndroidManifest.xml]
depends: []
added: 2026-12-18
---
Prepare final Amazon Appstore submission assets for the Fire TV app (`apps/firetv/`):
1280x720 promotional banner, 1920x1080 Fire TV screenshots, privacy policy disclosure
(local-only LAN communication, no external servers or telemetry), and CI keystore
release signing workflow.

## Docs & ADRs to update

- Capability matrix: add Fire TV distribution note under `CAST-04` if applicable.
- Architecture Decision Record: none expected.
- Release notes & try-out cards: update `tryout/fire-tv-pair-and-mirror.md` with store build verification.

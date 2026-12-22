---
id: mac-app-plays-and-carries-its-notices
title: The Mac app plays video on the Mac's own decoders and ships its licence notices
status: untested
priority: 2
area: mac
gear: [mac]
session: mac-desk
todos: []
added: 2026-12-22
last_tested: ""
---

## Setup

- A Mac, Apple silicon or Intel, with the newest `rexplayer-mac-universal.zip` from a CI run or release.
- An H.264 film, an HEVC film and a song.

## Steps to try

1. Unzip and open rexplayer.app; play each file, seek, pause and resume.
2. Right-click the app, Show Package Contents, and look for `LICENSE` and `THIRD-PARTY-NOTICES.md`.
3. In the same folder look under `runtimes`: only `macos-*` should be there.
4. Open Updates and check for updates.

## What good looks like

- All three play with sound in step; the statistics say VideoToolbox decodes on hardware where the Mac can.
- Both notice files are inside the bundle and no Windows or Linux library is.
- The update check answers (up to date, or an offer) without an error.

## Edge cases to poke

- Play a file whose video header is damaged (truncate a copy): it is refused with a message, not a crash.
- Open twenty files at once from Finder.

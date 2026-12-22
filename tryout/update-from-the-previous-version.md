---
id: update-from-the-previous-version
title: An installed rexplayer finds, downloads and installs the next version
status: untested
priority: 1
area: release
gear: [windows-pc, mac]
session: network-and-cast
todos: [updates-are-signed]
added: 2026-12-22
last_tested: ""
---

## Setup

- Install the release before the newest one from the releases page (Windows installer; the Mac zip on a Mac).
- Leave update checks at their default (daily).

## Steps to try

1. Open Preferences, Updates, and press **Check for updates now**.
2. Read the release notes shown, then download and choose to install now.
3. After it restarts, open About and read the version.
4. Repeat on the Mac.

## What good looks like

- The newer version is offered with its notes, the download finishes and verifies, and the app comes back on the new version with what was playing restored paused.
- The release page link opens this repository's release in the browser.
- The log names no address other than api.github.com and github.com for the update.

## Edge cases to poke

- Start the download, turn the network off half way, turn it on: it resumes rather than starting again.
- Choose install on close, then close: it installs without asking again.
- On Windows, look in the install folder afterwards: `LICENSE` and `THIRD-PARTY-NOTICES.md` are there.

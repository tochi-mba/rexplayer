---
id: phone-qr-remote-and-watched-folders
title: Phone QR pairing, remote playback, and phone watched folders UX
status: untested
priority: 1
area: remote
gear: [phone, laptop-only, fire-tv]
session: phone-qr-and-folders
todos: []
added: 2026-12-18
last_tested: ""
---

## Setup

- Launch rexplayer on desktop with at least one watched folder containing video and music files.
- Open View -> TV and phone and enable LAN connections so the QR code appears.
- Have a phone (Android Chrome or iOS Safari) on the same Wi-Fi network.

## Steps to try

1. Scan the QR code with the phone camera and open the link; confirm it auto-pairs and strips the token from the browser address bar.
2. In the Remote tab, test Play/Pause, seek slider, volume, and switching the Play on target between Phone, Desktop, and Fire TV.
3. In Library & Folders, browse desktop watched folders and play a track on the Phone inline player.
4. Open My Folders, tap Add folder, pick a phone folder (or multiple files on iOS), and test Rescan after adding a file.
5. Toggle Share with room on the phone folder, verify it appears in the Library device filter on another device, and tap Send to TV / Desktop to play it on the big screen.

## What good looks like

- QR link pairs in one tap with an HttpOnly session cookie; refreshing the page stays paired.
- Desktop, Fire TV, and other phones see shared phone folder items after upload.
- Phone local playback uses object URLs without unnecessary network round-trips.

## Edge cases to poke

- Open the base URL without `?token=` in a private tab and verify the 6-digit PIN gate blocks API calls until paired.
- Revoke the phone from desktop View -> TV and phone and verify the phone stops receiving events immediately.
- Test iOS Safari fallback when `showDirectoryPicker` is unavailable.

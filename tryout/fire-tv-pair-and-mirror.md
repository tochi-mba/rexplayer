---
id: fire-tv-pair-and-mirror
title: Amazon Fire TV auto-discovery, 6-digit pairing, UI mirroring, and playback
status: untested
priority: 1
area: tv
gear: [fire-tv, laptop-only]
session: fire-tv-living-room
todos: [fire-tv-store-submission-assets, tv-live-transcode-fallback]
added: 2026-12-18
last_tested: ""
---

## Setup

- Launch rexplayer on desktop and open View -> TV and phone.
- Enable "Allow TV and phone connections on this Wi-Fi" and note the 6-digit pairing code.
- Install and launch the rexplayer Fire TV app on a Fire TV Stick on the same Wi-Fi network.

## Steps to try

1. Confirm the desktop rexplayer instance appears automatically on the Fire TV discovery screen (or enter IP:port manually if Wi-Fi AP isolation blocks UDP).
2. Enter the 6-digit pairing code with the Fire TV D-pad and select Pair.
3. Open Library on desktop, switch views (Movies, Music, Folders), and search; verify the Fire TV mirror screen follows the active surface and view.
4. Pick a video with sidecar `.srt` or `.vtt` subtitles and play it on Fire TV (`Output: Fire TV`).
5. Seek forward/backward with the Fire TV remote, pause/resume from desktop, and switch Output back to Desktop.

## What good looks like

- Discovery finds the desktop in under 3 seconds with zero external servers.
- Mirror screen reflects now playing metadata, Up Next queue, and library state cleanly.
- Video, audio, seeking, and WebVTT subtitles play smoothly on Fire TV Media3 ExoPlayer.

## Edge cases to poke

- Restart rexplayer on desktop and verify the Fire TV reconnects with its saved device token without re-entering the PIN.
- Enter 5 wrong PINs to verify rate-limit lockout without crashing the desktop UI.
- Disconnect Fire TV Wi-Fi mid-stream and verify SSE auto-reconnects when Wi-Fi returns.

---
id: sound-through-real-speakers
title: Sound reaches the real output device cleanly on Windows
status: untested
priority: 1
area: audio
gear: [windows-pc, speakers]
session: sound-check
todos: []
added: 2026-12-22
last_tested: ""
---

## Setup

- A Windows PC with speakers or headphones; a second output device (Bluetooth or USB) if you have one.
- A stereo song you know well and a 5.1 film.

## Steps to try

1. Play the song: listen to the first ten seconds, pause, resume, seek.
2. Change the volume from quiet to full and mute.
3. Play the 5.1 film on stereo speakers.
4. While it plays, switch Windows' default output to the second device.
5. Let one song run into the next.

## What good looks like

- No click at start, pause, resume or seek; no drift between picture and sound after ten minutes.
- Speech in the 5.1 film is clear on two speakers (the centre is mixed in, not lost).
- Sound moves to the new device within a second or two, and playback carries on.
- Nothing automated proves any of this: CI has no audio device (`./dev.ps1 adapters` says so).

## Edge cases to poke

- Unplug the headphones mid-song.
- Set the device to 44.1 kHz then 192 kHz in Windows' sound settings and play a 48 kHz file.
- Play with another app holding the device in exclusive mode.

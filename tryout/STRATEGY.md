# rexplayer Manual Try-Out & Rig Test Strategy

This directory holds rexplayer's dedicated manual try-out cards (`tryout/*.md`) and the
day-to-day test plan managed by `scripts/tryout.py`.

## Core Rule: Never Hide Untested Features

**Features are NEVER hidden, disabled, or gated by `status: untested`.**

Every feature built on rexplayer ships live. Try-out cards exist purely so the owner
can see everything that changed, what gear and time each check needs, how to
test it cleanly (including edge cases), and where to log pass, fail, or
follow-up fixes.

## The 4-Layer Test Strategy

### Layer 1: Automated Verification (`./dev.ps1 check`)

Runs continuously on every change with zero external hardware required:

- `.NET` pure, repository, architecture, and capability-matrix suites (`./dev.ps1 test`)
- 100% line coverage gate (`./dev.ps1 gate`)
- Windows adapter tests (`./dev.ps1 adapters`) and UIA suites (`./dev.ps1 ui`)
- Phone Remote fake-DOM page tests (`node --test tests/remote/remote.test.mjs`)
- Python suites (`tests/todo`, `tests/tryout`) plus `scripts/todo.py check` and `scripts/tryout.py check`
- Amazon Fire TV JVM unit tests and APK build (`apps/firetv/gradlew.bat`)

### Layer 2: Headless Visual Proof (`artifacts/screenshots/`)

Deterministic UIA window and screenshot captures proving layout, theme parity, and
readability across Windows and macOS before testing on physical living-room gear.

### Layer 3: 5-Minute Laptop-Only Smoke (`laptop-5min`)

A fast pre-rig confidence pass requiring only the laptop (`gear: [laptop-only]`):

- Open rexplayer, open **View -> TV and phone**, enable LAN remote, verify 6-digit PIN and QR code
- Open the printed URL in a desktop browser tab to confirm live state mirroring and Up Next queue
- Check desktop playback, library search, and audio visualisations

### Layer 4: Hardware-Grouped Rig Try-Out Sessions

Grouped by physical setup so you only wire up each piece of gear once:

1. **`fire-tv-living-room`**: Amazon Fire TV Stick / Fire TV app pairing over Wi-Fi, live UI
   state mirroring (stage, library, Up Next), Media3 ExoPlayer streaming, HTTP Range seeking,
   and WebVTT subtitles.
2. **`phone-qr-and-folders`**: Phone QR code auto-pairing, browsing desktop watched folders,
   playing on Phone / Desktop / Fire TV, and Phone "My Folders" local watch + room sharing.
3. **`desktop-audio-video`**: Hardware video playback, WASAPI audio, HDMI speaker output,
   and USB external media folders.

## Day-to-Day Commands

```powershell
# See the full session-by-session plan
python scripts/tryout.py plan

# Filter plan or next card to the gear on hand
python scripts/tryout.py plan --gear fire-tv
python scripts/tryout.py next --session fire-tv-living-room

# Log a pass with notes
python scripts/tryout.py pass fire-tv-pair-and-mirror --note "Paired in 2s, 1080p MKV seek smooth"

# Log a failure and auto-create a matching todo/fix-<id>.md task
python scripts/tryout.py fail fire-tv-pair-and-mirror --note "Subtitles clipped on Fire OS 6" --make-todo

# Skip or reset a card
python scripts/tryout.py skip phone-qr-remote-and-watched-folders --note "Phone not on Wi-Fi"
python scripts/tryout.py reset fire-tv-pair-and-mirror

# Validate all cards
python scripts/tryout.py check

# Export a standalone dark-room checklist
python scripts/tryout.py export-html artifacts/tryouts.html
```

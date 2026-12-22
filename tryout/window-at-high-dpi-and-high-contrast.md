---
id: window-at-high-dpi-and-high-contrast
title: The Windows window is usable at 150 % scaling, in high contrast and in a right-to-left language
status: untested
priority: 2
area: ui
gear: [windows-pc, high-dpi-display]
session: displays
todos: [display-lanes-run-somewhere]
added: 2026-12-22
last_tested: ""
---

## Setup

- Windows display scaling at 150 % or more (Settings, Display, Scale), signed out and in again.
- For the second half: turn on a contrast theme (Settings, Accessibility, Contrast themes).

## Steps to try

1. Open rexplayer with nothing playing; look at the welcome stage and the player bar.
2. Open the library, visit Songs, and Tab through the rows.
3. Open Preferences and walk every page.
4. Turn the contrast theme on and repeat the three steps.
5. If you can, switch Windows to a right-to-left display language and open the queue.

## What good looks like

- Nothing is clipped, blurred or overlapping; every control can be reached by keyboard and shows where focus is.
- In high contrast every control has a visible border and readable text, with no colour-only state.
- These scenes run in no CI job, so this card is their only proof.

## Edge cases to poke

- Drag the window between a scaled and an unscaled display while a video plays.
- Shrink the window to its smallest size at 200 %.

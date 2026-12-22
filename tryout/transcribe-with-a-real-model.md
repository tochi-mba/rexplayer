---
id: transcribe-with-a-real-model
title: A real speech model downloads, verifies and transcribes a file
status: untested
priority: 2
area: captions
gear: [any-computer]
session: network-and-cast
todos: [speech-adapter-runs-a-real-model]
added: 2026-12-22
last_tested: ""
---

## Setup

- A fresh data folder, or remove any speech model already installed.
- A video or recording with a few minutes of clear English speech.

## Steps to try

1. Open the file and choose Transcribe; accept the download of the smallest model.
2. Watch the progress to the end.
3. Read the transcript against what is said, and show it as subtitles.
4. Export it as SRT and open the file.

## What good looks like

- Nothing is downloaded before you ask; the model's licence is shown; the file comes from huggingface.co.
- The words are mostly right and appear when they are spoken.
- Opening the file again uses the saved transcript and downloads nothing.

## Edge cases to poke

- Turn the network off half way through the download, then on: it resumes.
- Close the app while it transcribes and open it again.
- Transcribe a file with no speech at all.

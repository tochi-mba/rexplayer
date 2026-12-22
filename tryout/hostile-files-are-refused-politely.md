---
id: hostile-files-are-refused-politely
title: Damaged files are refused with a message and the app stays up
status: untested
priority: 2
area: security
gear: [any-computer]
session: desk-5min
todos: [parsers-slow-paths-checked]
added: 2026-12-22
last_tested: ""
---

## Setup

- A folder of copies of your own files to damage: an MP3, a FLAC, an OGG, an MP4, an MKV, an AVI, a GIF, an SRT.
- A hex editor, or `truncate`/`dd`.

## Steps to try

1. Cut each copy off at a third of its length and open it.
2. Overwrite a few hundred bytes near the start of each with random bytes and open it.
3. Put all of them in a folder and add the folder to the library.
4. Open Media information on one that still plays.

## What good looks like

- Each either plays what is intact or says in plain words that the file is damaged.
- The library scan finishes; memory use stays flat; the window never stops answering.
- The log has a line for each refusal, with no stack overflow or out-of-memory report.

## Edge cases to poke

- Rename a GIF to .mp4 and an MP4 to .mp3: content decides, not the name.
- Open an empty file and a file of zeros 1 GB long.

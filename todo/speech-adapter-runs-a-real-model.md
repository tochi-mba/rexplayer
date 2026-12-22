---
id: speech-adapter-runs-a-real-model
title: A test runs the speech adapter on a real model when one is installed
status: open
priority: 2
area: tests
files: [src/Rex.Media.Speech/WhisperHearer.cs, src/Rex.Media.Speech/WhisperTranscriber.cs, docs/capability-matrix.json]
depends: []
added: 2026-12-22
---

SUB-19 (local transcription) is verified by tests that use a stand-in hearer. Nothing runs
`Rex.Media.Speech`, the only code that touches Whisper.net, so a broken adapter or a package update
that changes its behaviour passes every check.

Do: a test project or class that loads the tiny English model when it is present (as
`Rex.Media.Vision.Windows.Tests` does for vision models: skip by name when absent), transcribes a
short committed speech fixture and asserts the words and that the times rise. Have one CI job fetch
the model (it is pinned by size and SHA-256 in `SpeechModels`) and cache it.

Done when: breaking `WhisperHearer` fails that job, and the SUB-19 row rests on it.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: SUB-19 gains the adapter test as a proof.
- `docs/adr/`: none expected.
- `tryout/`: the card `transcribe-with-a-real-model` covers the hand check until then.
- Implementer note: add any other docs found while building.

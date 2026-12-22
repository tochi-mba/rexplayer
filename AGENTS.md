# Working on rexplayer

Instructions for anyone, human or agent, changing this repository. The rules here are enforced by
tests where a test can enforce them; the rest are enforced in review.

## Rules that are never broken

1. **The name rule.** This repository describes rexplayer only in its own terms. It never names other
   media players or their organisations: not in code, comments, tests, fixture names, docs, the site,
   commit messages, pull requests or release notes. The feature list is rexplayer's own
   [capability matrix](docs/capability-matrix.md). `RepositoryTests.NoTrackedTextNamesTheBannedProducts`
   checks every tracked file, and CI checks commit and pull-request text.
2. **Clean room.** Implementations come from published specifications, format documentation,
   papers and observed behaviour only. Never read the source code of other media players or
   media frameworks. Every file in `Containers`, `Codecs.Software`, `Subtitles`, `Net`, `Cast` and
   `Discs` starts with a `// Spec:` line naming the document and clause it implements.
3. **No third-party runtime code**, with two recorded exceptions. The product depends on the .NET
   base library and the Windows App SDK; CsWin32 generates bindings at compile time. Test and build
   tools are listed in ADR-0002. The exceptions run model weights and nothing else: vision models
   run through Windows ML (ADR-0019: the ONNX Runtime in the Windows App SDK,
   `Microsoft.WindowsAppSDK.ML`, referenced by `Rex.Media.Vision.WindowsML` alone), and speech
   models run through Whisper.net (ADR-0023: MIT, referenced by `Rex.Media.Speech` alone). Weights
   are never bundled in the installer, are downloaded only after the user opts in, are verified
   against a SHA-256 pinned in the source, carry a permissive licence (Apache-2.0, MIT or BSD;
   never AGPL, GPL or non-commercial), and every feature works without them, falling back to
   rexplayer's own algorithms. A new runtime package needs a new ADR, a line in
   `THIRD-PARTY-NOTICES.md` and a person's review: `RepositoryTests` fail on any other package,
   and Dependabot never merges a product package by itself.
4. **Patents.** rexplayer's own decoders exist only for codecs whose patents have expired or that are
   royalty-free (docs/adr/0009). Patented codecs decode through Windows Media Foundation.
5. **Every pure line is tested.** Every file in `tests/coverage-required.txt` keeps 100 % line
   coverage; a new pure file is added to the list in the same change.
6. **Long suites run in the background.** Locally, run `./dev.ps1 test` (the pure suite); leave the
   full and UI suites to CI or run them in the background.
7. **Commits.** Plain imperative English, no conventional prefixes, no co-author trailers (an
   agent's tool may add one by default: remove it). CI checks both in a pull request's commits.
   One change per pull request, rebase-merged. A release is a change of `Version` in `Directory.Build.props`
   with a matching CHANGELOG heading, committed as "Version X.Y.Z so the release publishes".
8. **Parity.** rexplayer ships on Windows and macOS from one tag. A feature lands on both shells, or
   its row in `docs/capability-matrix.json` says `gap` with a note and an issue; `docs/parity.md`
   (generated) is the list of every difference, and it is read in every review (ADR-0020).

## Who answers for a change

Much of this repository is written with agents. That changes who types, not who answers.

- **A person stands behind every change.** Whoever opens a pull request has read all of its
  diff, can explain what each part does and why, and answers for it afterwards. "The agent wrote
  it" is not an explanation. That is why commits carry no co-author trailers (rule 7).
- **A check is evidence, not understanding.** Green CI says the checks passed. It does not say
  the change is right, or that the checks test what their names say. A test added with a change
  is read as closely as the change: it must fail when the behaviour it names is broken.
- **A claim is as strong as what enforces it.** A capability row says `verified` only while a
  test that would fail without the feature runs on that platform; a rule in this file is either
  enforced by a test or CI step that is named beside it, or it is a review duty and says so.
  When a claim and the code disagree, fix one of them in the same change.
- **An agent says what it did not do.** A report of work lists what was not run, not verified
  or left out, in the same breath as what passed.
- **Some changes are never left to automation**: a new runtime package or an update to one, a
  change to what the app sends over the network, a change to the updater or the release
  workflows, and a new warning suppression. A person decides these and says so in the pull request.

## The to-do list and the try-outs

`todo/` is the shared list of work, one file per task; `scripts/todo.py` reads and claims it
(`todo/README.md`). Before starting work that is on it, `python scripts/todo.py claim <id>` (set
`REXPLAYER_TODO_OWNER` to your session's name); it refuses a task someone else holds. Delete the
task's file (`todo.py done <id>`) in the change that finishes it, and `add` work you find and will
not do now, so nothing an agent noticed is lost in a chat. A task that waits on the owner is
`blocked` and says what it waits for. Keep a task to what one change can finish.

`tryout/` holds what only a person at real hardware can check, one card per check
(`tryout/STRATEGY.md`); `scripts/tryout.py plan` groups them by the gear they need. Add a card in
the change that makes something CI cannot run, hear or see, and `reset` a card when you change what
it checks. A card never gates or hides a feature, and a passed card is not a `verified` row: only
a test or a recorded hardware run is. CI runs `todo.py check` and `tryout.py check`.

## Machine interface

`rexplay` is the stable surface for scripts and agents.

- `rexplay agent capabilities` prints one JSON line describing the build: version, commands,
  options, container formats and decoders.
- Any command with `--json` prints exactly one JSON document and never prompts:
  `{"ok":true,"protocolVersion":1,"command":"<name>","data":{...}}` or
  `{"ok":false,"protocolVersion":1,"command":"<name>","error":{"type":"...","message":"..."}}`.
- Exit codes: 0 success, 1 failure.
- `rexplay play <file> --aout wav:<path>` plays headless as fast as possible into a capture file,
  which is how CI proves the engine on machines with no audio device.
- `rexplay snapshot <file> --at <time> --out <png> --json` saves the exact picture shown at a
  moment, decoded by Windows for H.264 and HEVC: the quickest way to see what a video holds.

The protocol version changes only when a field's meaning changes or a field disappears.

## Layout

| Path | What it holds |
|---|---|
| `src/Rex.Media.Primitives` | Time, rationals, bit reading, CRCs, pooled buffers, the media model |
| `src/Rex.Media.Diagnostics` | The rotating log and exception summaries |
| `src/Rex.Media.IO` | Byte sources (file, memory, slice) and the parsing cursor |
| `src/Rex.Media.Containers` | Format probing and demuxers |
| `src/Rex.Media.Codecs` | Decoder contracts and the decode ladder |
| `src/Rex.Media.Codecs.Software` | rexplayer's own decoders |
| `src/Rex.Media.Video` | Picture formats' colour maths (H.273), letterboxing, the PNG writer, the presenter contract |
| `src/Rex.Media.Video.D3D11` | The Direct3D 11 presenter: GPU colour conversion into a window or offscreen |
| `src/Rex.Media.Codecs.MediaFoundation` | The adapter to Windows' decoders (AAC, AC-3, E-AC-3; video next) |
| `src/Rex.Media.Audio` | Resampler, mixer, volume, sinks, device-format policy |
| `src/Rex.Media.Audio.Wasapi` | The Windows audio adapter |
| `src/Rex.Media.Engine` | The media session: mailbox, state machine, clocks, pipeline threads |
| `src/Rex.Media.AppCore` | The command line and everything the app shares with it |
| `src/Rex.Media.Vision` | Optional downloaded models: the catalogue, the installer, tensors and the interfaces Subject Lock calls |
| `src/Rex.Media.Vision.WindowsML` | Runs the downloaded models through Windows ML (ADR-0019) |
| `src/Rex.Media.Subtitles` | Subtitle and lyric formats, read into timed cues |
| `src/Rex.Media.Library` | The media library: its store, scanning, details people changed, downloads |
| `src/Rex.Media.Settings` | The typed settings and what is remembered between runs |
| `src/Rex.Media.Faces` | Finding faces in pictures, rexplayer's own algorithm |
| `src/Rex.Media.Speech` | Runs downloaded speech models through Whisper.net (ADR-0023); the only project that references it |
| `src/Rex.Media.Interop` | CsWin32 bindings and the only Windows `unsafe` code |
| `src/Rex.Media.Interop.Mac` | The Mac's native calls (VideoToolbox, AudioToolbox, ImageIO, Metal) |
| `src/Rex.Media.Codecs.Apple` | The adapter to the Mac's decoders, the counterpart of `Codecs.MediaFoundation` |
| `src/Rex.Media.Audio.CoreAudio` | The Mac audio adapter |
| `src/Rex.Media.Video.Metal` | The Metal presenter, the counterpart of `Video.D3D11` |
| `src/Rex.Media.Cli` | `rexplay.exe`, the composition root of the command line |
| `src/Rex.Media.Cli.Mac` | `rexplay` on the Mac |
| `src/Rex.Media.App` | The Windows window (WinUI): views only, deciding nothing AppCore can decide |
| `src/Rex.Media.App.Mac` | The Mac window (AppKit), held to the same rule |
| `src/Rex.Media.Updater` | `rexupdate.exe`: waits for the app to close, then starts the verified installer |
| `tests/Rex.Media.App.Tests` | The window suite: the real Windows app through UI Automation, and its screenshots |
| `tests/Rex.Media.Tests` | The pure suite: unit, engine and repository tests |
| `tests/Rex.Fuzz` | The libFuzzer entry point for the parsers in `tests/Rex.Media.TestKit/FuzzTargets.cs` (nightly `fuzz.yml`) |
| `tests/Rex.Media.Windows.Tests` | The adapter suite: Windows components driven for real, checked against independent decoders |
| `tests/Rex.Media.Vision.Windows.Tests` | The downloaded models run for real on the processor and the graphics card (skipped when absent) |
| `tests/Rex.Media.TestKit` | Builders, signals, fakes and the `[Capability]` attribute |
| `tools/PerfTour` | The measuring tool behind `./dev.ps1 measure`: drives the published player and times what people feel |
| `todo/` | The shared list of work, one file per task (`scripts/todo.py`) |
| `tryout/` | Cards for what a person checks by hand on real hardware (`scripts/tryout.py`) |
| `site/` | The website, checked by `scripts/check_site.py` and `tests/site` |
| `installer/` | The Inno Setup installer and its build script |
| `docs/` | Architecture, decisions, the capability matrix, testing and fixtures |

Data lives in `%LocalAppData%\REX\rexplayer`; the installer puts the programs in
`%LocalAppData%\Programs\rexplayer`.

## Invariants

- A media session changes state only on its mailbox thread, and only along the transitions in
  `SessionStateMachine`.
- Media data never crosses threads except through `BoundedQueue`, which hands over ownership; a seek
  starts a new generation and everything older is disposed unread.
- Every blocking wait on the audio side uses the generation's cancellation token, so a seek or a stop
  interrupts it at once.
- Parsers throw `MediaFormatException` for bad input and nothing else.
- Native calls live only in `Rex.Media.Interop` (`RepositoryTests.NativeCallsLiveOnlyInInterop`).
- Adapters (WASAPI, Media Foundation, Direct3D) make no decisions; the policy they follow lives in a
  pure, tested class.

## Testing

| Suite | Command | What it proves |
|---|---|---|
| Pure | `./dev.ps1 test` then `./dev.ps1 gate` | Every engine decision, exact samples, the repository rules |
| Adapters | `./dev.ps1 adapters` | Windows' own components (Media Foundation decoders) give what an independent decoder gives |
| Performance | `./dev.ps1 perf` | Throughput and costs hold against `tests/perf-baselines.json`; steady-state playback allocates nothing |
| Whole player | `./dev.ps1 measure [-LowEnd]` (local, needs FFmpeg) | Launch, opening, seeking, steady playback, memory, the panels and the library, measured as people feel them, also on an imitation of a weak computer |
| Window | `./dev.ps1 ui` (opens windows; run it in the background) | The real rexplayer.exe, driven through UI Automation with no audible sound |
| Command line | `./dev.ps1 smoke` | The published `rexplay.exe` keeps its JSON contract and plays a fixture exactly |
| Site | `./dev.ps1 site`, `node --test tests/site/app.test.mjs`, `npx playwright test` | The site's links, assets, accessibility and behaviour |

Tests that prove a row of the capability matrix carry `[Capability("ID")]`; a row may be marked
verified on a platform only while such a test runs there. A portable test proves every platform;
a test in a platform project (`Rex.Media.Windows.Tests`, `Rex.Media.App.Tests`) proves its own.

## Generated files

`docs/capability-matrix.md` and `docs/parity.md` are generated from `docs/capability-matrix.json`.
Never edit them by hand: change the JSON, then run the tests with `REXPLAYER_WRITE_DOCS=1`.

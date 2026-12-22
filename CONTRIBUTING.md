# Contributing

Read [AGENTS.md](AGENTS.md) first: it holds the rules every change follows.

## Build and test

You need the .NET 10 SDK, Python 3, Node 22 and, to build the installer, Inno Setup 6.

```powershell
./dev.ps1 build    # warnings are errors
./dev.ps1 test     # the pure suite, with coverage
./dev.ps1 gate     # every required line covered
./dev.ps1 adapters # the Windows adapter suite
./dev.ps1 perf     # throughput against the committed baselines, and zero steady-state allocation
./dev.ps1 ui       # the real window through UI Automation (it opens windows)
./dev.ps1 check    # build, format check, test, gate and adapters: run it before you push
```

## Test layers

| Layer | Where | What it proves |
|---|---|---|
| Unit and property | `tests/Rex.Media.Tests/<Area>` | One rule per test, with signals and fixtures built in code |
| Engine | `tests/Rex.Media.Tests/Engine` | Whole sessions against a recording sink: exact samples, seeks, failures |
| Command line | `tests/Rex.Media.Tests/AppCore` and `./dev.ps1 smoke` | The commands in-process, then the published executable |
| Windows adapters | `tests/Rex.Media.Windows.Tests` | Media Foundation and other system components, driven for real and compared with independent decoders |
| Repository | `tests/Rex.Media.Tests/Repository` | The rules in AGENTS.md that a test can check |
| Website | `tests/site` | The checker, the page script and the real page in a browser |

## Checklists

**Adding a format reader or decoder**

1. Start the file with `// Spec:` naming the document and clause.
2. Build fixtures in code with `WavBuilder`-style builders, or describe a committed fixture in
   `docs/fixtures.md`.
3. Register it in `MediaRegistries`.
4. Test every header field, every error path and a round trip through the engine.
5. Add its files to `tests/coverage-required.txt`, and its row's status per platform in
   `docs/capability-matrix.json` with a `[Capability]` test.

**Adding a command-line option**

1. Add it to `CliReference` so help, capabilities and the docs list it.
2. Parse it in `CliApplication` with a plain-words error for bad values.
3. Test the good path, every bad value, and machine mode.

**Every change**

- Plain words in sentence case; an error message says what to do next.
- A CHANGELOG entry for anything a user would notice.
- No new warning suppressions without a written reason beside them (in `.editorconfig`, the
  project file, or the `Justification` of the attribute).
- Work you found and did not do is a task in `todo/`; a task you finished is deleted in the
  same change; something only a person can check has a card in `tryout/`.
- You have read the whole diff and can explain it, whoever or whatever typed it
  (AGENTS.md, "Who answers for a change").

## Shipping

One pull request per change, branched from an up-to-date `main`, rebase-merged. CI must be green;
a red job is fixed, never retried blindly. `./dev.ps1 check` is the local part of CI, not all of
it: perf, the window tests, packaging, the Mac and Linux suites and the site run only there.
Updates to tools are merged by Dependabot once CI passes; updates to the packages that ship in
the installer are read and merged by a person. To release, change `Version` in `Directory.Build.props`,
add the matching CHANGELOG heading, and commit "Version X.Y.Z so the release publishes". The
pipeline publishes the installer, the portable zip and their checksums. Published releases are never
replaced.

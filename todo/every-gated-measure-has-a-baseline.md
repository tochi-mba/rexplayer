---
id: every-gated-measure-has-a-baseline
title: Every performance measure that is meant to gate has a ci-windows baseline
status: open
priority: 2
area: perf
files: [tests/perf-baselines.json, tests/Rex.Media.Windows.Tests/Perf/PerfBaselines.cs, .github/workflows/ci.yml]
depends: []
added: 2026-12-22
---

`tests/perf-baselines.json` holds five measures. `PerfBaselines.AtLeast` and `AtMost` assert nothing
for a measure with no baseline, and the suite calls them for many more (visuals, effects, colour
conversion, library scan, subject removal, transcript merges, subtitle buffer). CI now prints a
warning naming each one.

Do: take the values from a green run's `perf-measurements` artifact (`ci-windows.json`), commit them
as baselines, and then turn the warning into a failure so a new measure cannot be added without one.

Done when: the perf job has no "no ci-windows baseline" warning and fails if one appears.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

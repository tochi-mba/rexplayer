---
id: coverage-gate-reads-this-runs-report
title: The coverage gate reads the report the last test run wrote, or fails
status: open
priority: 3
area: tests
files: [dev.ps1]
depends: []
added: 2026-12-22
---

`Invoke-Gate` takes the newest `coverage.cobertura.xml` anywhere under the repository. After a test
run that failed before writing one, `./dev.ps1 gate` passes on an old report. CI is not affected.

Do: write the report to one fixed path, delete it when `test` starts, and have `gate` read only it.

Done when: `gate` after a failed `test` says there is no report.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

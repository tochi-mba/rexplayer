---
id: suppressions-carry-a-reason
title: A test checks that every warning suppression says why
status: open
priority: 3
area: tests
files: [tests/Rex.Media.Tests/Repository/RepositoryTests.cs, .editorconfig, Directory.Build.props, Directory.Build.targets]
depends: []
added: 2026-12-22
---

CONTRIBUTING asks for a written reason beside every suppression. All of today's have one (eight
severities in `.editorconfig`, `NoWarn` in four project files, seven `#pragma warning disable`, six
`[SuppressMessage]`), but nothing checks a new one.

Do: a repository test that fails on a `#pragma warning disable` with no comment on its line or the
line above, a `SuppressMessage` with no `Justification`, and a `NoWarn` with no XML comment before it.

Done when: adding a bare `#pragma warning disable CS0168` fails the pure suite.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

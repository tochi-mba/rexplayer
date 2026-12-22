# Parity ledger

Every row of the [capability matrix](capability-matrix.md) where the platforms differ, generated from
`capability-matrix.json`. Parity policy: **preview**. Under *preview* a row may be further along on one
platform while the other catches up; under *locked* every must row is verified on both platforms or marked not
applicable with a reason, and CI blocks a release otherwise (ADR-0020). A **gap** is a difference someone has
accepted for now: its note says why and its issue says who closes it.

Totals: 7 rows differ (5 must), 2 not applicable, 1 gaps.

## Audio

| ID | Capability | Priority | Windows | macOS | Note |
|---|---|---|---|---|---|
| AU-18 | Visualisations | should | verified | built |  |

## Video & rendering

| ID | Capability | Priority | Windows | macOS | Note |
|---|---|---|---|---|---|
| VID-01 | Hardware decoding policy | must | built | verified |  |

## UI surface

| ID | Capability | Priority | Windows | macOS | Note |
|---|---|---|---|---|---|
| UI-01 | Main window | must | verified | built |  |

## Platform integration

| ID | Capability | Priority | Windows | macOS | Note |
|---|---|---|---|---|---|
| WIN-03 | Explorer verbs | must | planned | not-applicable | Explorer verbs are Windows' own; on macOS the Finder's Open With comes from the file associations (WIN-02). |
| WIN-04 | AutoPlay handlers | should | planned | not-applicable | AutoPlay has no macOS equivalent. |
| WIN-14 | Crash recovery | must | built | verified |  |

## Look

| ID | Capability | Priority | Windows | macOS | Note |
|---|---|---|---|---|---|
| LOOK-04 | Library | must | built | gap | The Mac library has the navigation column, banner, search, sorting, grouping and list of Windows, but not yet its Music home, Albums, Artists, Genres, Movies, TV Shows, Podcasts, Audiobooks and Playlists pages, the grid view, descending sort or the filters by progress and folder; its list is paged where Windows scrolls. (#626) |

---
id: windows-shell-caps-what-it-downloads
title: The Windows window reads no more of a reply than it can use
status: open
priority: 2
area: security
files: [src/Rex.Media.App/MainWindow.Artwork.cs, src/Rex.Media.App/MainWindow.Metadata.cs, src/Rex.Media.App/MainWindow.CataloguePick.cs, src/Rex.Media.App/MainWindow.DetailsParts.cs, src/Rex.Media.App/MainWindow.OnlineLyrics.cs]
depends: []
added: 2026-12-22
---

The lookups for artwork, details and lyrics buffer the whole reply (HttpClient allows 2 GB), and the
lyrics size check reads only Content-Length, so a chunked reply is buffered before it is checked. A
lookup server, or anyone between, can make the app hold gigabytes. Not yet verified by running.

Do: one helper in `Rex.Media.AppCore` that reads a reply up to a stated limit and refuses more
(pure, covered), used by every lookup on both shells; set `MaxResponseContentBufferSize` as well.

Done when: a test server that never stops sending is cut off at the limit in a pure test.

## Docs & ADRs to update

- `CHANGELOG.md`: none unless a limit is ever hit by a real reply.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

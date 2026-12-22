---
id: parsers-slow-paths-checked
title: The slow and overflowing paths the parser audit could not confirm are tested or closed
status: open
priority: 3
area: security
files: [src/Rex.Media.Containers/Ogg/OggDemuxer.cs, src/Rex.Media.Containers/Flac/FlacDemuxer.cs, src/Rex.Media.Containers/Mp4/Mp4Demuxer.cs, src/Rex.Media.Containers/Matroska/MatroskaHeaders.cs]
depends: []
added: 2026-12-22
---

The December 2026 parser audit fixed fifteen confirmed faults and listed these as plausible, unverified:

- Ogg: a failed page CRC rescans from the next byte after checksumming up to 64 KB, so a file of
  false page headers costs about 2000 times its size in processor time.
- FLAC: `FrameLength` with the largest stated frame size and dense false headers rescans up to the
  frame bound for every small packet (quadratic).
- MP4: `Locate`/`Seek` can overflow when the duration comes from a timescale-1 track and the main
  track's timescale is near 2^31; the chapter track reader can make 50 million seeks in the constructor.
- Matroska: a `SamplingFrequency` of 0, negative or not a number reaches the decoder.
- An XSPF `<duration>` and embedded subtitle times beyond any clock.
- Vorbis: 256 codebooks of four million vector values each stay inside the per-book limit.

Do: for each, build the input in code, measure or reproduce, then bound it or record here why it
is safe. Add each as a fuzz corpus seed where a target reads it.

Done when: each line above has a test or a sentence saying why none is needed.

## Docs & ADRs to update

- `CHANGELOG.md`: none: internal.
- `docs/capability-matrix.json`: no row changes.
- `docs/adr/`: none expected.
- `tryout/`: no card needed.
- Implementer note: add any other docs found while building.

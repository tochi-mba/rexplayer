# Security

## Reporting a problem

Report security problems privately through
[GitHub's private vulnerability reporting](https://github.com/tochi-mba/rexplayer/security/advisories/new)
rather than in a public issue. Include the rexplayer version (`rexplay version`) and, if a file
triggers the problem, a description of how it was made rather than the file itself until we ask.

## What rexplayer may do

- Read the media you open, and nothing else on your disk.
- Write its settings, library and logs to `%LocalAppData%\REX\rexplayer`, and capture files only where
  you tell it to.
- Use the network for the addresses you open, and for these and nothing else:
  - **Update checks**, on by default (daily; weekly or off in Settings): the latest release is
    read from api.github.com, and an update is downloaded from this repository's releases on
    github.com. Nothing about you or your library is sent.
  - **Online lookups**, off until you turn them on: titles, artists and album names from your
    library are sent to musicbrainz.org, coverartarchive.org, api.tvmaze.com, openlibrary.org,
    wikidata.org, wikipedia.org and lrclib.net to fetch details, artwork and lyrics.
  - **Optional models**, only when you ask for one: speech and vision models are downloaded from
    huggingface.co and raw.githubusercontent.com and checked against a SHA-256 in the source.
  - **Links you click** (a trailer, the help page, a release page) open in your browser.

## What rexplayer never does

- Collect telemetry or analytics, or require an account.
- Run code from a media file. Media is parsed by code written to treat every byte as hostile: every
  parser rejects impossible values, and parsers are fuzzed nightly (`fuzz.yml` runs every target
  in `FuzzTargets`).
- Ask for administrator rights. It installs and runs for the current user only.

## What is not yet protected

- **Updates are checked for damage, not for who made them.** An update is taken only from this
  repository's releases over HTTPS, and its SHA-256 is compared with the checksum published beside
  it. The checksum comes from the same place as the installer, so it proves an intact download,
  not the publisher: someone who could publish to the releases page could publish both. The
  installer and the Mac app are not yet signed with a key held outside GitHub.

---
id: updates-are-signed
title: An update proves who published it, not only that it arrived whole
status: blocked
priority: 1
area: release
files: [src/Rex.Media.AppCore/Updates/UpdateCheck.cs, installer/build.ps1, .github/workflows/ci.yml, SECURITY.md]
depends: []
added: 2026-12-22
---

Blocked: the owner has to choose and hold a signing key. Nothing here can be decided by an agent.

An update is taken only from this repository's releases, and its SHA-256 is compared with the checksum
published beside it. Both come from the same place, so whoever can publish a release can publish both.
SECURITY.md says so under "What is not yet protected".

Do: sign the installer, the zip and the Mac bundle's zip in the release job with a key that is not
a GitHub secret anyone with write access can read (a minisign or Ed25519 key kept offline, or a code
signing certificate), commit the public key in the source, and have `UpdateCheck.Verify` refuse an
update whose signature does not match.

Done when: an update with a correct checksum and a wrong or missing signature is refused in a pure
test, and SECURITY.md's "not yet protected" entry is gone.

## Docs & ADRs to update

- `CHANGELOG.md`: say that updates are now signed.
- `docs/capability-matrix.json`: TOOL-09 details gain the signature check.
- `docs/adr/`: a record of the key, where it lives and how it is rotated.
- `tryout/`: add a card: update a real install from the previous version.
- Implementer note: add any other docs found while building.

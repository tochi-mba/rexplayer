# ADR-0002: No third-party runtime code

Status: accepted (2026-10-05)

## Context

rexplayer is meant to be REX code end to end, and every dependency is something to track for the life of the product.

## Decision

The runtime closure is the .NET base library and the Windows App SDK. CsWin32 is a compile-time generator. Build and test tools are allowed: Inno Setup, xunit.v3, Microsoft code coverage, Node, Playwright and axe for the site, and the Python standard library. `RepositoryTests.ProductPackagesAreOnlyTheOnesTheDependencyRecordAllows` enforces the product list.

The FFmpeg command line is a fixture tool only: `scripts/make-fixtures.ps1` uses it to encode a few committed test files with an encoder rexplayer did not write, so a misreading of a specification shared by rexplayer's own encoder and decoder cannot hide. Nothing builds, tests or ships with it.

## Consequences

Everything media-related is written here, so the project owns its bugs and its pace.

## Amendments

- 2026-10-12 ([ADR-0019](0019-optional-models-through-windows-ml.md)): the product may run model weights
  through Windows ML, the ONNX Runtime and DirectML that ship with the Windows App SDK
  (`Microsoft.WindowsAppSDK.ML`, listed in the product packages so the adapter can reference it alone).
  Weights are never bundled, are downloaded only after the user opts in, are verified by a SHA-256
  pinned in the source, carry a permissive licence, and every feature works without them.
  `RepositoryTests.ProductPackagesAreOnlyTheOnesTheDependencyRecordAllows` allows this one addition
  and only in `Rex.Media.Vision.WindowsML`.
- 2026-10-13 ([ADR-0023](0023-speech-recognition-through-whisper-net.md)): the product may run
  downloaded speech models through Whisper.net (`Whisper.net` and `Whisper.net.Runtime`, MIT, which
  bring `Microsoft.Extensions.AI.Abstractions` and the whisper.cpp native runtime with them),
  referenced by `Rex.Media.Speech` alone, on the same terms as the weights above. This is
  third-party runtime code inside the installer, the only such code besides Microsoft's.
- 2026-12-22: every component that ships is named with its licence in `THIRD-PARTY-NOTICES.md`,
  which travels with the installer, the zip and the Mac app. The package test also fails on a
  product project that references a package outside the Product list, on a version set outside
  `Directory.Packages.props`, and on an unlabelled group. Dependabot merges tool updates by itself
  once CI passes, and never a product package: a person reads and merges those.

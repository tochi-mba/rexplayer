# ADR-0024: Zero-server LAN Fire TV companion and QR phone remote

## Status

Accepted

## Context

People want to pair an Amazon Fire TV or phone directly with rexplayer on the local network, mirror the desktop UI state (stage, library, watched folders, Up Next queue, transport state), stream library media directly to the TV or browser, and share media from phones into the room without any cloud accounts or external relay servers.

Under ADR-0002 (no third-party runtime dependencies in `.NET`), the core player cannot pull in web server frameworks or QR encoder libraries. At the same time, web browsers on phones enforce strict sandbox boundaries on local filesystems: Safari on iOS does not expose persistent `showDirectoryPicker` handles at all, and browsers cannot listen on raw TCP/HTTP sockets to serve files directly to a Fire TV.

## Decision

1. **`Rex.Media.Net` on pure .NET BCL**: Implement the embedded HTTP/1.1 + Server-Sent Events server (`LocalHttpServer`, `HttpWire`), UDP broadcast discovery (`LanDiscoveryResponder` on port `45871` responding to `REX-DISCOVER v1`), LAN interface ranking (`LanInterfaces`), pairing security (`PairingAuth` with 6-digit PIN, single-click QR session token, constant-time token comparison, IP lockout/PIN rotation, CSRF origin/content-type checks, and `RemoteEnabled = false` by default), and a clean-room ISO/IEC 18004 QR matrix encoder (`QrCode`).
2. **Unified `RemoteHub` and `RemoteRouter` in `Rex.Media.AppCore`**: Serve both the native Fire TV app (`apps/firetv`) and the embedded mobile PWA (`Remote/WebAssets`) over the same API (`/api/v1/info`, `/pair`, `/state`, `/events`, `/command`, `/library`, `/devices`, `/devices/folders`, `/phone/upload`, `/media/{id}`, `/subtitles/{id}`, `/artwork/{id}`) using opaque item IDs so remote clients can never supply raw host filesystem paths.
3. **Native Fire TV companion app (`apps/firetv`)**: Built in Kotlin + Jetpack Compose for TV (`androidx.tv:tv-material`) + Media3 ExoPlayer (`minSdk 25` for Fire OS 6+), discovering desktops over UDP broadcast (plus manual URL entry fallback), pairing via 6-digit PIN, subscribing to SSE state snapshots, and playing streamed video with range seeking and WebVTT subtitles.
4. **Honest mobile watched-folder UX**: Phones pair by scanning rexplayer's QR code in **View -> TV and phone** and get a **My Folders** tab:
   - On Android/Chrome and desktop mobile browsers supporting File System Access (`showDirectoryPicker`), the user can pick folders, store handles in IndexedDB across reloads, rescan for new files, and share folder listings with the room.
   - On iOS/Safari where `showDirectoryPicker` is unavailable, the UI falls back honestly to `<input webkitdirectory>` / multi-file selection and IndexedDB metadata.
   - Because browser pages cannot act as LAN HTTP servers for a Fire TV, choosing to play a phone file on PC or Fire TV uploads it over local Wi-Fi into rexplayer's local shared media store first (`POST /api/v1/phone/upload`), after which every connected device streams it normally.

## Consequences

- Zero external servers, zero accounts, and zero third-party `.NET` runtime packages.
- All remote services remain off by default (`PlayerSettings.RemoteEnabled = false`) and must be explicitly turned on from **View -> TV and phone** on both Windows and macOS shells.
- Mobile browsers never pretend to watch OS folders silently in the background when the browser API forbids it.

# Rex Player for Fire TV

Native Android TV / Fire TV companion app (`minSdk 25` for Fire OS 6+) built with Jetpack Compose for TV (`androidx.tv:tv-material`) and Media3 ExoPlayer.

## What it does

- Discovers Rex Player instances on the local Wi-Fi network via UDP (`REX-DISCOVER v1` on port `45871`) with zero external servers.
- Pairs using the 6-digit PIN shown in Rex Player's **View -> TV and phone** window (or a manual `host:port` entry).
- Mirrors Rex Player's live desktop UI state over Server-Sent Events (`/api/v1/events`), including stage metadata, library views, Up Next queue, connected devices, and playback state.
- Plays videos directly on Fire TV via ExoPlayer with range-seek HTTP streaming (`/api/v1/media/{itemId}`), embedded WebVTT subtitles (`/api/v1/subtitles/{itemId}`), and D-pad transport controls.

## Build and test

From `apps/firetv`:

```powershell
.\gradlew.bat :app:testDebugUnitTest :app:assembleDebug
```

To sideload to a Fire TV Stick over ADB:

```powershell
adb install -r app\build\outputs\apk\debug\app-debug.apk
```

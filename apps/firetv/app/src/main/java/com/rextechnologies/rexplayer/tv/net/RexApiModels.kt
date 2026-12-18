package com.rextechnologies.rexplayer.tv.net

data class DiscoveredServer(
    val host: String,
    val port: Int,
    val name: String,
    val version: String,
    val protocol: Int,
) {
    val baseUrl: String get() = "http://$host:$port"
}

data class ServerInfo(
    val protocolVersion: Int,
    val hostName: String,
    val appVersion: String,
    val requiresPairing: Boolean,
)

data class PairResult(
    val ok: Boolean,
    val deviceId: String,
    val deviceName: String,
    val deviceKind: String,
    val token: String,
    val hostName: String,
)

data class PlaybackSnapshot(
    val state: String = "Idle",
    val itemId: String? = null,
    val title: String = "",
    val artist: String? = null,
    val album: String? = null,
    val kind: String? = null,
    val hasVideo: Boolean = false,
    val positionSeconds: Double = 0.0,
    val durationSeconds: Double = 0.0,
    val canSeek: Boolean = false,
    val speed: Double = 1.0,
    val volume: Double = 1.0,
    val muted: Boolean = false,
    val repeat: String = "Off",
    val shuffle: Boolean = false,
    val streamUrl: String? = null,
    val artworkUrl: String? = null,
    val subtitleUrl: String? = null,
    val activeLyricLine: String? = null,
    val osdMessage: String? = null,
    val failure: String? = null,
)

data class QueueItemDto(
    val index: Int,
    val itemId: String,
    val title: String,
    val artist: String?,
    val kind: String,
    val durationSeconds: Double?,
    val isCurrent: Boolean,
    val sourceDevice: String,
    val streamUrl: String,
)

data class FolderDto(
    val id: String,
    val name: String,
    val deviceId: String,
    val deviceName: String,
    val deviceKind: String,
    val itemCount: Int,
    val synced: Boolean,
    val readOnly: Boolean,
)

data class DeviceDto(
    val id: String,
    val name: String,
    val kind: String,
    val online: Boolean,
    val sharedFolderCount: Int,
)

data class LibraryItemDto(
    val itemId: String,
    val title: String,
    val subtitle: String,
    val artist: String?,
    val album: String?,
    val kind: String,
    val durationSeconds: Double?,
    val folderId: String,
    val deviceId: String,
    val deviceName: String,
    val streamUrl: String,
    val artworkUrl: String?,
    val subtitleUrl: String?,
    val isPlaying: Boolean,
    val sizeBytes: Long,
)

data class LibraryBrowseResult(
    val total: Int,
    val folders: List<FolderDto>,
    val items: List<LibraryItemDto>,
)

data class RemoteStateSnapshot(
    val protocolVersion: Int = 1,
    val hostName: String = "",
    val appVersion: String = "",
    val activeSurface: String = "stage",
    val libraryView: String = "Home",
    val librarySearch: String = "",
    val playlistVisible: Boolean = false,
    val fullScreen: Boolean = false,
    val minimalInterface: Boolean = false,
    val visualizer: String = "Spectrum",
    val showLyrics: Boolean = true,
    val subtitlesEnabled: Boolean = true,
    val outputTarget: String = "desktop",
    val playback: PlaybackSnapshot = PlaybackSnapshot(),
    val queue: List<QueueItemDto> = emptyList(),
    val watchedFolders: List<FolderDto> = emptyList(),
    val connectedDevices: List<DeviceDto> = emptyList(),
    val revision: Long = 0,
    val serverTimeMs: Long = 0,
)

data class SseEvent(
    val event: String,
    val data: String,
)

object RexApiParser {

    fun parseDiscoveryReply(host: String, jsonText: String): DiscoveredServer? {
        return runCatching {
            val obj = MiniJson.parseObject(jsonText)
            val port = obj.intVal("port", 0)
            val name = obj.strVal("name", "")
            if (port <= 0 || name.isBlank()) {
                return null
            }
            DiscoveredServer(
                host = host,
                port = port,
                name = name,
                version = obj.strVal("version", ""),
                protocol = obj.intVal("protocol", 1),
            )
        }.getOrNull()
    }

    fun parseServerInfo(jsonText: String): ServerInfo {
        val obj = MiniJson.parseObject(jsonText)
        return ServerInfo(
            protocolVersion = obj.intVal("protocolVersion", 1),
            hostName = obj.strVal("hostName", "Rex Player"),
            appVersion = obj.strVal("appVersion", ""),
            requiresPairing = obj.boolVal("requiresPairing", true),
        )
    }

    fun parsePairResult(jsonText: String): PairResult {
        val obj = MiniJson.parseObject(jsonText)
        return PairResult(
            ok = obj.boolVal("ok", false),
            deviceId = obj.strVal("deviceId", ""),
            deviceName = obj.strVal("deviceName", "Fire TV"),
            deviceKind = obj.strVal("deviceKind", "tv"),
            token = obj.strVal("token", ""),
            hostName = obj.strVal("hostName", "Rex Player"),
        )
    }

    fun parsePlayback(jsonText: String): PlaybackSnapshot = parsePlaybackMap(MiniJson.parseObject(jsonText))

    internal fun parsePlaybackMap(obj: Map<String, Any?>?): PlaybackSnapshot {
        if (obj == null) return PlaybackSnapshot()
        return PlaybackSnapshot(
            state = obj.strVal("state", "Idle"),
            itemId = obj.nullableStr("itemId"),
            title = obj.strVal("title", ""),
            artist = obj.nullableStr("artist"),
            album = obj.nullableStr("album"),
            kind = obj.nullableStr("kind"),
            hasVideo = obj.boolVal("hasVideo", false),
            positionSeconds = obj.doubleVal("positionSeconds", 0.0),
            durationSeconds = obj.doubleVal("durationSeconds", 0.0),
            canSeek = obj.boolVal("canSeek", false),
            speed = obj.doubleVal("speed", 1.0),
            volume = obj.doubleVal("volume", 1.0),
            muted = obj.boolVal("muted", false),
            repeat = obj.strVal("repeat", "Off"),
            shuffle = obj.boolVal("shuffle", false),
            streamUrl = obj.nullableStr("streamUrl"),
            artworkUrl = obj.nullableStr("artworkUrl"),
            subtitleUrl = obj.nullableStr("subtitleUrl"),
            activeLyricLine = obj.nullableStr("activeLyricLine"),
            osdMessage = obj.nullableStr("osdMessage"),
            failure = obj.nullableStr("failure"),
        )
    }

    fun parseState(jsonText: String): RemoteStateSnapshot {
        val obj = MiniJson.parseObject(jsonText)
        return RemoteStateSnapshot(
            protocolVersion = obj.intVal("protocolVersion", 1),
            hostName = obj.strVal("hostName", "Rex Player"),
            appVersion = obj.strVal("appVersion", ""),
            activeSurface = obj.strVal("activeSurface", "stage"),
            libraryView = obj.strVal("libraryView", "Home"),
            librarySearch = obj.strVal("librarySearch", ""),
            playlistVisible = obj.boolVal("playlistVisible", false),
            fullScreen = obj.boolVal("fullScreen", false),
            minimalInterface = obj.boolVal("minimalInterface", false),
            visualizer = obj.strVal("visualizer", "Spectrum"),
            showLyrics = obj.boolVal("showLyrics", true),
            subtitlesEnabled = obj.boolVal("subtitlesEnabled", true),
            outputTarget = obj.strVal("outputTarget", "desktop"),
            playback = parsePlaybackMap(obj.objVal("playback")),
            queue = parseQueue(obj.arrVal("queue")),
            watchedFolders = parseFolders(obj.arrVal("watchedFolders")),
            connectedDevices = parseDevices(obj.arrVal("connectedDevices")),
            revision = obj.longVal("revision", 0L),
            serverTimeMs = obj.longVal("serverTimeMs", 0L),
        )
    }

    fun parseLibraryBrowse(jsonText: String): LibraryBrowseResult {
        val obj = MiniJson.parseObject(jsonText)
        val itemsArr = obj.arrVal("items")
        val items = ArrayList<LibraryItemDto>(itemsArr.size)
        for (raw in itemsArr) {
            val it = raw.asMap() ?: continue
            items.add(
                LibraryItemDto(
                    itemId = it.strVal("itemId", ""),
                    title = it.strVal("title", ""),
                    subtitle = it.strVal("subtitle", ""),
                    artist = it.nullableStr("artist"),
                    album = it.nullableStr("album"),
                    kind = it.strVal("kind", "Video"),
                    durationSeconds = it.nullableDouble("durationSeconds"),
                    folderId = it.strVal("folderId", ""),
                    deviceId = it.strVal("deviceId", ""),
                    deviceName = it.strVal("deviceName", ""),
                    streamUrl = it.strVal("streamUrl", ""),
                    artworkUrl = it.nullableStr("artworkUrl"),
                    subtitleUrl = it.nullableStr("subtitleUrl"),
                    isPlaying = it.boolVal("isPlaying", false),
                    sizeBytes = it.longVal("sizeBytes", 0L),
                ),
            )
        }
        return LibraryBrowseResult(
            total = obj.intVal("total", items.size),
            folders = parseFolders(obj.arrVal("folders")),
            items = items,
        )
    }

    private fun parseQueue(arr: List<Any?>): List<QueueItemDto> {
        val list = ArrayList<QueueItemDto>(arr.size)
        for (i in arr.indices) {
            val it = arr[i].asMap() ?: continue
            list.add(
                QueueItemDto(
                    index = it.intVal("index", i),
                    itemId = it.strVal("itemId", ""),
                    title = it.strVal("title", ""),
                    artist = it.nullableStr("artist"),
                    kind = it.strVal("kind", "Video"),
                    durationSeconds = it.nullableDouble("durationSeconds"),
                    isCurrent = it.boolVal("isCurrent", false),
                    sourceDevice = it.strVal("sourceDevice", ""),
                    streamUrl = it.strVal("streamUrl", ""),
                ),
            )
        }
        return list
    }

    private fun parseFolders(arr: List<Any?>): List<FolderDto> {
        val list = ArrayList<FolderDto>(arr.size)
        for (raw in arr) {
            val it = raw.asMap() ?: continue
            list.add(
                FolderDto(
                    id = it.strVal("id", ""),
                    name = it.strVal("name", ""),
                    deviceId = it.strVal("deviceId", ""),
                    deviceName = it.strVal("deviceName", ""),
                    deviceKind = it.strVal("deviceKind", ""),
                    itemCount = it.intVal("itemCount", 0),
                    synced = it.boolVal("synced", false),
                    readOnly = it.boolVal("readOnly", true),
                ),
            )
        }
        return list
    }

    private fun parseDevices(arr: List<Any?>): List<DeviceDto> {
        val list = ArrayList<DeviceDto>(arr.size)
        for (raw in arr) {
            val it = raw.asMap() ?: continue
            list.add(
                DeviceDto(
                    id = it.strVal("id", ""),
                    name = it.strVal("name", ""),
                    kind = it.strVal("kind", ""),
                    online = it.boolVal("online", false),
                    sharedFolderCount = it.intVal("sharedFolderCount", 0),
                ),
            )
        }
        return list
    }

    @Suppress("UNCHECKED_CAST")
    private fun Any?.asMap(): Map<String, Any?>? = this as? Map<String, Any?>

    private fun Map<String, Any?>.strVal(key: String, default: String): String =
        (this[key] as? String) ?: default

    private fun Map<String, Any?>.nullableStr(key: String): String? =
        (this[key] as? String)?.ifEmpty { null }

    private fun Map<String, Any?>.intVal(key: String, default: Int): Int =
        (this[key] as? Number)?.toInt() ?: default

    private fun Map<String, Any?>.longVal(key: String, default: Long): Long =
        (this[key] as? Number)?.toLong() ?: default

    private fun Map<String, Any?>.doubleVal(key: String, default: Double): Double =
        (this[key] as? Number)?.toDouble() ?: default

    private fun Map<String, Any?>.nullableDouble(key: String): Double? =
        (this[key] as? Number)?.toDouble()

    private fun Map<String, Any?>.boolVal(key: String, default: Boolean): Boolean =
        (this[key] as? Boolean) ?: default

    @Suppress("UNCHECKED_CAST")
    private fun Map<String, Any?>.objVal(key: String): Map<String, Any?>? =
        this[key] as? Map<String, Any?>

    @Suppress("UNCHECKED_CAST")
    private fun Map<String, Any?>.arrVal(key: String): List<Any?> =
        (this[key] as? List<Any?>) ?: emptyList()
}

class SseLineParser {
    private var currentEvent: String = "message"
    private val dataLines = StringBuilder()

    fun feedLine(line: String): SseEvent? {
        if (line.isEmpty()) {
            if (dataLines.isEmpty()) {
                currentEvent = "message"
                return null
            }
            val payload = dataLines.toString()
            val event = SseEvent(currentEvent, payload)
            currentEvent = "message"
            dataLines.setLength(0)
            return event
        }
        if (line.startsWith(":")) {
            return null
        }
        if (line.startsWith("event:")) {
            currentEvent = line.substringAfter("event:").trim()
        } else if (line.startsWith("data:")) {
            val value = line.substringAfter("data:").removePrefix(" ")
            if (dataLines.isNotEmpty()) {
                dataLines.append('\n')
            }
            dataLines.append(value)
        }
        return null
    }
}

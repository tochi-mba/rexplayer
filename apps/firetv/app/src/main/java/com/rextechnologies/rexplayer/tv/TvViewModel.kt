package com.rextechnologies.rexplayer.tv

import android.app.Application
import android.os.Build
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.rextechnologies.rexplayer.tv.net.ApiOutcome
import com.rextechnologies.rexplayer.tv.net.DiscoveredServer
import com.rextechnologies.rexplayer.tv.net.LanDiscovery
import com.rextechnologies.rexplayer.tv.net.LibraryItemDto
import com.rextechnologies.rexplayer.tv.net.PairingStore
import com.rextechnologies.rexplayer.tv.net.PlaybackSnapshot
import com.rextechnologies.rexplayer.tv.net.PlaybackSyncPolicy
import com.rextechnologies.rexplayer.tv.net.RemoteStateSnapshot
import com.rextechnologies.rexplayer.tv.net.RexApiClient
import com.rextechnologies.rexplayer.tv.net.RexApiParser
import com.rextechnologies.rexplayer.tv.net.SavedPairing
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class TvUiState(
    val pairing: SavedPairing? = null,
    val discoveredServers: List<DiscoveredServer> = emptyList(),
    val selectedServerUrl: String = "",
    val pinInput: String = "",
    val isScanning: Boolean = false,
    val isPairing: Boolean = false,
    val connected: Boolean = false,
    val statusMessage: String? = null,
    val errorMessage: String? = null,
    val remoteState: RemoteStateSnapshot = RemoteStateSnapshot(),
    val libraryItems: List<LibraryItemDto> = emptyList(),
    val selectedSection: String = "Mirror",
    val selectedFolderId: String? = null,
    val activeTvMediaUrl: String? = null,
    val activeTvSubtitleUrl: String? = null,
    val activeTvTitle: String = "",
    val activeTvSubtitle: String? = null,
    val activeTvPlayWhenReady: Boolean = false,
    val activeTvSeekSeconds: Double? = null,
    val activeTvItemId: String? = null,
    val showPlayerScreen: Boolean = false,
)

class TvViewModel(application: Application) : AndroidViewModel(application) {
    private val store = PairingStore(application)
    private val client = RexApiClient()

    private val _uiState = MutableStateFlow(TvUiState())
    val uiState: StateFlow<TvUiState> = _uiState.asStateFlow()

    private var streamJob: Job? = null
    private var currentTvPositionSeconds: Double = 0.0

    init {
        val saved = store.load()
        if (saved != null) {
            _uiState.update { it.copy(pairing = saved, selectedServerUrl = saved.baseUrl) }
            startSession(saved)
        } else {
            scanLan()
        }
    }

    fun scanLan() {
        viewModelScope.launch {
            _uiState.update { it.copy(isScanning = true, errorMessage = null) }
            val found = LanDiscovery.discover()
            _uiState.update { state ->
                val selected = state.selectedServerUrl.ifBlank { found.firstOrNull()?.baseUrl.orEmpty() }
                state.copy(
                    isScanning = false,
                    discoveredServers = found,
                    selectedServerUrl = selected,
                )
            }
        }
    }

    fun selectServerUrl(url: String) {
        _uiState.update { it.copy(selectedServerUrl = url, errorMessage = null) }
    }

    fun appendPinDigit(digit: Char) {
        _uiState.update { state ->
            if (state.pinInput.length >= 6) state else state.copy(pinInput = state.pinInput + digit, errorMessage = null)
        }
    }

    fun backspacePin() {
        _uiState.update { state ->
            if (state.pinInput.isEmpty()) state else state.copy(pinInput = state.pinInput.dropLast(1))
        }
    }

    fun clearPin() {
        _uiState.update { it.copy(pinInput = "", errorMessage = null) }
    }

    fun pairWithPin() {
        val state = _uiState.value
        if (state.selectedServerUrl.isBlank() || state.pinInput.length != 6) return

        viewModelScope.launch {
            _uiState.update { it.copy(isPairing = true, errorMessage = null, statusMessage = "Connecting to Rex Player...") }
            val deviceName = Build.MODEL?.takeIf { it.isNotBlank() } ?: "Fire TV"
            when (val res = client.pair(state.selectedServerUrl, state.pinInput, deviceName)) {
                is ApiOutcome.Ok -> {
                    val saved = SavedPairing(
                        baseUrl = state.selectedServerUrl,
                        token = res.value.token,
                        serverName = res.value.hostName,
                        deviceId = res.value.deviceId,
                    )
                    store.save(saved)
                    _uiState.update {
                        it.copy(
                            pairing = saved,
                            pinInput = "",
                            isPairing = false,
                            statusMessage = null,
                            errorMessage = null,
                        )
                    }
                    startSession(saved)
                }
                is ApiOutcome.Err -> {
                    _uiState.update {
                        it.copy(
                            isPairing = false,
                            statusMessage = null,
                            errorMessage = res.message,
                        )
                    }
                }
            }
        }
    }

    fun unpair() {
        streamJob?.cancel()
        store.clear()
        _uiState.update {
            TvUiState(
                discoveredServers = it.discoveredServers,
                selectedServerUrl = it.selectedServerUrl,
            )
        }
        scanLan()
    }

    fun selectSection(section: String) {
        _uiState.update { it.copy(selectedSection = section, selectedFolderId = null) }
        refreshLibrary(viewForSection(section), null)
    }

    fun selectFolder(folderId: String?) {
        _uiState.update { it.copy(selectedFolderId = folderId) }
        refreshLibrary("All", folderId)
    }

    fun playItemOnTv(itemId: String) {
        val pairing = _uiState.value.pairing ?: return
        viewModelScope.launch {
            client.sendCommand(
                baseUrl = pairing.baseUrl,
                token = pairing.token,
                action = "play-item",
                itemId = itemId,
                outputTarget = "tv",
            )
        }
    }

    fun playQueueIndex(index: Int) {
        val pairing = _uiState.value.pairing ?: return
        viewModelScope.launch {
            client.sendCommand(
                baseUrl = pairing.baseUrl,
                token = pairing.token,
                action = "play-queue-index",
                queueIndex = index,
            )
        }
    }

    fun sendCommand(action: String, positionSeconds: Double? = null) {
        val pairing = _uiState.value.pairing ?: return
        viewModelScope.launch {
            client.sendCommand(
                baseUrl = pairing.baseUrl,
                token = pairing.token,
                action = action,
                positionSeconds = positionSeconds,
            )
        }
    }

    fun setOutputTarget(target: String) {
        val pairing = _uiState.value.pairing ?: return
        viewModelScope.launch {
            client.sendCommand(
                baseUrl = pairing.baseUrl,
                token = pairing.token,
                action = "set-output",
                outputTarget = target,
            )
        }
    }

    fun openTvPlayerFromBanner() {
        val state = _uiState.value
        val pairing = state.pairing ?: return
        val pb = state.remoteState.playback
        val itemId = pb.itemId ?: return
        activatePlayerForPlayback(pairing, pb, itemId, state.remoteState.subtitlesEnabled)
    }

    fun closePlayerScreen() {
        _uiState.update { it.copy(showPlayerScreen = false) }
    }

    fun updateCurrentTvPosition(seconds: Double) {
        currentTvPositionSeconds = seconds
    }

    private fun startSession(pairing: SavedPairing) {
        streamJob?.cancel()
        streamJob = viewModelScope.launch {
            when (val initial = client.fetchState(pairing.baseUrl, pairing.token)) {
                is ApiOutcome.Ok -> applySnapshot(pairing, initial.value, explicitPlayOnTv = false)
                is ApiOutcome.Err -> {
                    if (initial.statusCode == 401 || initial.statusCode == 403) {
                        unpair()
                        return@launch
                    }
                }
            }
            refreshLibrary("All", null)

            client.streamEvents(
                baseUrl = pairing.baseUrl,
                token = pairing.token,
                onConnectionChanged = { live ->
                    _uiState.update { it.copy(connected = live) }
                },
                onEvent = { sse ->
                    when (sse.event) {
                        "state" -> {
                            runCatching { RexApiParser.parseState(sse.data) }.getOrNull()?.let { snapshot ->
                                applySnapshot(pairing, snapshot, explicitPlayOnTv = false)
                            }
                        }
                        "play_on_tv" -> {
                            runCatching { RexApiParser.parsePlayback(sse.data) }.getOrNull()?.let { pb ->
                                val itemId = pb.itemId
                                if (!itemId.isNullOrBlank()) {
                                    activatePlayerForPlayback(pairing, pb, itemId, _uiState.value.remoteState.subtitlesEnabled)
                                }
                            }
                        }
                        "bye" -> {
                            unpair()
                        }
                    }
                },
            )
        }
    }

    private fun refreshLibrary(view: String, folderId: String?) {
        val pairing = _uiState.value.pairing ?: return
        viewModelScope.launch {
            if (view == "Mirror") {
                val mirrorView = _uiState.value.remoteState.libraryView.ifBlank { "All" }
                val res = client.fetchLibrary(pairing.baseUrl, pairing.token, mirrorView, folderId, null, null)
                if (res is ApiOutcome.Ok) {
                    _uiState.update { it.copy(libraryItems = res.value.items) }
                }
            } else {
                val res = client.fetchLibrary(pairing.baseUrl, pairing.token, view, folderId, null, null)
                if (res is ApiOutcome.Ok) {
                    _uiState.update { it.copy(libraryItems = res.value.items) }
                }
            }
        }
    }

    private fun applySnapshot(pairing: SavedPairing, snapshot: RemoteStateSnapshot, explicitPlayOnTv: Boolean) {
        val stateBefore = _uiState.value
        val decision = PlaybackSyncPolicy.reconcile(
            snapshot = snapshot,
            thisDeviceId = pairing.deviceId,
            loadedItemId = stateBefore.activeTvItemId,
            currentTvPositionSeconds = currentTvPositionSeconds,
            isExplicitPlayOnTv = explicitPlayOnTv,
        )

        _uiState.update { st ->
            var next = st.copy(remoteState = snapshot)
            if (!decision.shouldPlayOnTv) {
                next = next.copy(activeTvPlayWhenReady = false)
            } else if (decision.loadItemId != null) {
                next = next.copy(
                    activeTvItemId = decision.loadItemId,
                    activeTvMediaUrl = client.mediaUrl(pairing.baseUrl, decision.loadItemId, pairing.token),
                    activeTvSubtitleUrl = decision.loadSubtitlePath?.let { client.subtitleUrl(pairing.baseUrl, decision.loadItemId, pairing.token) },
                    activeTvTitle = snapshot.playback.title,
                    activeTvSubtitle = snapshot.playback.artist,
                    activeTvPlayWhenReady = decision.playWhenReady,
                    activeTvSeekSeconds = decision.seekToSeconds,
                    showPlayerScreen = true,
                )
            } else {
                next = next.copy(
                    activeTvPlayWhenReady = decision.playWhenReady,
                    activeTvSeekSeconds = decision.seekToSeconds ?: st.activeTvSeekSeconds,
                )
            }
            next
        }

        if (stateBefore.selectedSection == "Mirror" && stateBefore.remoteState.libraryView != snapshot.libraryView) {
            refreshLibrary("Mirror", null)
        }
    }

    private fun activatePlayerForPlayback(
        pairing: SavedPairing,
        pb: PlaybackSnapshot,
        itemId: String,
        subtitlesEnabled: Boolean,
    ) {
        _uiState.update {
            it.copy(
                activeTvItemId = itemId,
                activeTvMediaUrl = client.mediaUrl(pairing.baseUrl, itemId, pairing.token),
                activeTvSubtitleUrl = if (subtitlesEnabled && !pb.subtitleUrl.isNullOrBlank()) {
                    client.subtitleUrl(pairing.baseUrl, itemId, pairing.token)
                } else {
                    null
                },
                activeTvTitle = pb.title,
                activeTvSubtitle = pb.artist,
                activeTvPlayWhenReady = pb.state.equals("Playing", ignoreCase = true) || pb.state == "Idle",
                activeTvSeekSeconds = pb.positionSeconds.takeIf { p -> p > 0.5 },
                showPlayerScreen = true,
            )
        }
    }

    private fun viewForSection(section: String): String = when (section) {
        "Videos" -> "Videos"
        "Songs" -> "Songs"
        "Mirror" -> _uiState.value.remoteState.libraryView.ifBlank { "All" }
        else -> "All"
    }
}

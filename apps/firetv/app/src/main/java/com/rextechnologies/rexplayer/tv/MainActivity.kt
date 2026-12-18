package com.rextechnologies.rexplayer.tv

import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import com.rextechnologies.rexplayer.tv.ui.MirrorHomeScreen
import com.rextechnologies.rexplayer.tv.ui.PairScreen
import com.rextechnologies.rexplayer.tv.ui.RexTvTheme
import com.rextechnologies.rexplayer.tv.ui.TvPlayerScreen

class MainActivity : ComponentActivity() {
    private val viewModel: TvViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            RexTvTheme {
                val state by viewModel.uiState.collectAsState()

                LaunchedEffect(state.showPlayerScreen) {
                    if (state.showPlayerScreen) {
                        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                    } else {
                        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                    }
                }

                when {
                    state.pairing == null -> {
                        PairScreen(
                            servers = state.discoveredServers,
                            selectedServerUrl = state.selectedServerUrl,
                            pin = state.pinInput,
                            isScanning = state.isScanning,
                            isPairing = state.isPairing,
                            statusMessage = state.statusMessage,
                            errorMessage = state.errorMessage,
                            onSelectServer = viewModel::selectServerUrl,
                            onRescan = viewModel::scanLan,
                            onDigit = viewModel::appendPinDigit,
                            onBackspace = viewModel::backspacePin,
                            onClearPin = viewModel::clearPin,
                            onPair = viewModel::pairWithPin,
                        )
                    }
                    state.showPlayerScreen && !state.activeTvMediaUrl.isNullOrBlank() -> {
                        TvPlayerScreen(
                            title = state.activeTvTitle,
                            subtitle = state.activeTvSubtitle,
                            mediaUrl = state.activeTvMediaUrl ?: "",
                            subtitleUrl = state.activeTvSubtitleUrl,
                            playWhenReady = state.activeTvPlayWhenReady,
                            targetPositionSeconds = state.activeTvSeekSeconds,
                            onBack = viewModel::closePlayerScreen,
                            onPositionUpdate = viewModel::updateCurrentTvPosition,
                            onPlayPauseCommand = { viewModel.sendCommand("play-pause") },
                            onSeekCommand = { pos -> viewModel.sendCommand("seek", pos) },
                        )
                    }
                    else -> {
                        MirrorHomeScreen(
                            serverName = state.pairing?.serverName.orEmpty(),
                            connected = state.connected,
                            state = state.remoteState,
                            items = state.libraryItems,
                            selectedSection = state.selectedSection,
                            selectedFolderId = state.selectedFolderId,
                            onSelectSection = viewModel::selectSection,
                            onSelectFolder = viewModel::selectFolder,
                            onPlayItemOnTv = viewModel::playItemOnTv,
                            onSendCommand = viewModel::sendCommand,
                            onSetOutputTarget = viewModel::setOutputTarget,
                            onOpenTvPlayer = viewModel::openTvPlayerFromBanner,
                            onPlayQueueIndex = viewModel::playQueueIndex,
                            onUnpair = viewModel::unpair,
                        )
                    }
                }
            }
        }
    }
}

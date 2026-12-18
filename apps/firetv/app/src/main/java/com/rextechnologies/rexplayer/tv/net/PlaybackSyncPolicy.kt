package com.rextechnologies.rexplayer.tv.net

import kotlin.math.abs

data class TvPlayerCommand(
    val shouldPlayOnTv: Boolean,
    val loadItemId: String? = null,
    val loadStreamPath: String? = null,
    val loadSubtitlePath: String? = null,
    val seekToSeconds: Double? = null,
    val playWhenReady: Boolean = false,
)

object PlaybackSyncPolicy {
    private const val DRIFT_TOLERANCE_SECONDS = 2.0

    fun isTvTarget(outputTarget: String, thisDeviceId: String): Boolean {
        val norm = outputTarget.lowercase()
        if (norm == "tv" || norm == "both") return true
        return norm == "tv:${thisDeviceId.lowercase()}"
    }

    fun reconcile(
        snapshot: RemoteStateSnapshot,
        thisDeviceId: String,
        loadedItemId: String?,
        currentTvPositionSeconds: Double,
        isExplicitPlayOnTv: Boolean = false,
    ): TvPlayerCommand {
        val playback = snapshot.playback
        val activeOnTv = isExplicitPlayOnTv || isTvTarget(snapshot.outputTarget, thisDeviceId)
        val itemId = playback.itemId
        if (!activeOnTv || itemId.isNullOrBlank() || playback.streamUrl.isNullOrBlank() || playback.state == "Idle") {
            return TvPlayerCommand(shouldPlayOnTv = false)
        }

        val itemChanged = loadedItemId != itemId
        val shouldPlay = playback.state.equals("Playing", ignoreCase = true)
        val seekTarget = when {
            itemChanged && playback.positionSeconds > 0.5 -> playback.positionSeconds
            !itemChanged && abs(currentTvPositionSeconds - playback.positionSeconds) > DRIFT_TOLERANCE_SECONDS -> playback.positionSeconds
            else -> null
        }

        return TvPlayerCommand(
            shouldPlayOnTv = true,
            loadItemId = if (itemChanged) itemId else null,
            loadStreamPath = if (itemChanged) playback.streamUrl else null,
            loadSubtitlePath = if (itemChanged && snapshot.subtitlesEnabled) playback.subtitleUrl else null,
            seekToSeconds = seekTarget,
            playWhenReady = shouldPlay,
        )
    }
}

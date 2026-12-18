package com.rextechnologies.rexplayer.tv

import com.rextechnologies.rexplayer.tv.net.PlaybackSnapshot
import com.rextechnologies.rexplayer.tv.net.PlaybackSyncPolicy
import com.rextechnologies.rexplayer.tv.net.RemoteStateSnapshot
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PlaybackSyncPolicyTest {

    private fun sampleSnapshot(outputTarget: String, pos: Double = 30.0, state: String = "Playing"): RemoteStateSnapshot {
        return RemoteStateSnapshot(
            outputTarget = outputTarget,
            subtitlesEnabled = true,
            playback = PlaybackSnapshot(
                state = state,
                itemId = "m1",
                title = "Demo",
                positionSeconds = pos,
                durationSeconds = 120.0,
                streamUrl = "/api/v1/media/m1",
                subtitleUrl = "/api/v1/subtitles/m1",
            ),
        )
    }

    @Test
    fun doesNotPlayWhenDesktopOnly() {
        val cmd = PlaybackSyncPolicy.reconcile(
            snapshot = sampleSnapshot("desktop"),
            thisDeviceId = "tv-1",
            loadedItemId = null,
            currentTvPositionSeconds = 0.0,
        )
        assertFalse(cmd.shouldPlayOnTv)
    }

    @Test
    fun loadsNewItemAndSubtitlesWhenTargetingThisTv() {
        val cmd = PlaybackSyncPolicy.reconcile(
            snapshot = sampleSnapshot("tv:tv-1", pos = 15.0),
            thisDeviceId = "tv-1",
            loadedItemId = null,
            currentTvPositionSeconds = 0.0,
        )
        assertTrue(cmd.shouldPlayOnTv)
        assertEquals("m1", cmd.loadItemId)
        assertEquals("/api/v1/subtitles/m1", cmd.loadSubtitlePath)
        assertEquals(15.0, cmd.seekToSeconds!!, 0.001)
        assertTrue(cmd.playWhenReady)
    }

    @Test
    fun ignoresSmallDriftAndSeeksOnlyOnLargeDrift() {
        val smallDrift = PlaybackSyncPolicy.reconcile(
            snapshot = sampleSnapshot("both", pos = 31.2),
            thisDeviceId = "tv-1",
            loadedItemId = "m1",
            currentTvPositionSeconds = 30.0,
        )
        assertTrue(smallDrift.shouldPlayOnTv)
        assertNull(smallDrift.loadItemId)
        assertNull(smallDrift.seekToSeconds)

        val largeDrift = PlaybackSyncPolicy.reconcile(
            snapshot = sampleSnapshot("both", pos = 65.0),
            thisDeviceId = "tv-1",
            loadedItemId = "m1",
            currentTvPositionSeconds = 30.0,
        )
        assertEquals(65.0, largeDrift.seekToSeconds!!, 0.001)
    }
}

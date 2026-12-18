package com.rextechnologies.rexplayer.tv

import com.rextechnologies.rexplayer.tv.net.RexApiParser
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RexApiModelsTest {

    @Test
    fun parsesDiscoveryReplyAndRejectsMalformed() {
        val valid = RexApiParser.parseDiscoveryReply(
            "192.168.1.42",
            """{"protocol":1,"name":"Living Room PC","port":45870,"version":"0.36.0"}""",
        )
        assertNotNull(valid)
        assertEquals("http://192.168.1.42:45870", valid!!.baseUrl)
        assertEquals("Living Room PC", valid.name)

        assertNull(RexApiParser.parseDiscoveryReply("192.168.1.42", """{"name":"Broken","port":0}"""))
        assertNull(RexApiParser.parseDiscoveryReply("192.168.1.42", "not-json"))
    }

    @Test
    fun parsesPairAndSnapshotState() {
        val pair = RexApiParser.parsePairResult(
            """{"ok":true,"deviceId":"tv-1","deviceName":"Fire Stick 4K","deviceKind":"tv","token":"secret","hostName":"Studio"}""",
        )
        assertTrue(pair.ok)
        assertEquals("tv-1", pair.deviceId)
        assertEquals("secret", pair.token)

        val stateJson = """
            {
              "protocolVersion": 1,
              "hostName": "Studio",
              "appVersion": "0.36.0",
              "activeSurface": "library",
              "libraryView": "Videos",
              "outputTarget": "tv:tv-1",
              "subtitlesEnabled": true,
              "playback": {
                "state": "Playing",
                "itemId": "item-9",
                "title": "Sample Movie",
                "artist": "Director",
                "hasVideo": true,
                "positionSeconds": 42.5,
                "durationSeconds": 120.0,
                "streamUrl": "/api/v1/media/item-9",
                "subtitleUrl": "/api/v1/subtitles/item-9"
              },
              "queue": [
                {"index":0,"itemId":"item-9","title":"Sample Movie","kind":"Video","isCurrent":true,"sourceDevice":"Studio","streamUrl":"/api/v1/media/item-9"}
              ],
              "watchedFolders": [
                {"id":"f1","name":"Movies","deviceId":"desktop","deviceName":"Studio","deviceKind":"desktop","itemCount":12,"synced":true,"readOnly":true}
              ],
              "connectedDevices": [
                {"id":"tv-1","name":"Fire Stick 4K","kind":"tv","online":true,"sharedFolderCount":0}
              ]
            }
        """.trimIndent()

        val state = RexApiParser.parseState(stateJson)
        assertEquals("library", state.activeSurface)
        assertEquals("Videos", state.libraryView)
        assertEquals("item-9", state.playback.itemId)
        assertEquals(42.5, state.playback.positionSeconds, 0.001)
        assertEquals(1, state.queue.size)
        assertEquals(1, state.watchedFolders.size)
        assertEquals(1, state.connectedDevices.size)
    }
}

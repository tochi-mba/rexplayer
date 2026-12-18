package com.rextechnologies.rexplayer.tv

import com.rextechnologies.rexplayer.tv.net.SseLineParser
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class SseParserTest {

    @Test
    fun parsesMultiLineEventAndIgnoresComments() {
        val parser = SseLineParser()
        assertNull(parser.feedLine(": keepalive"))
        assertNull(parser.feedLine("event: state"))
        assertNull(parser.feedLine("data: {\"line\":1,"))
        assertNull(parser.feedLine("data: \"ok\":true}"))
        val evt = parser.feedLine("")

        assertNotNull(evt)
        assertEquals("state", evt!!.event)
        assertEquals("{\"line\":1,\n\"ok\":true}", evt.data)
    }

    @Test
    fun emptyFlushDoesNotEmit() {
        val parser = SseLineParser()
        assertNull(parser.feedLine(""))
        assertNull(parser.feedLine("event: ping"))
        assertNull(parser.feedLine(""))
    }
}

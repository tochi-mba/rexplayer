package com.rextechnologies.rexplayer.tv.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.SocketTimeoutException

object LanDiscovery {
    const val DEFAULT_UDP_PORT = 45871
    private val PROBE_BYTES = "REX-DISCOVER v1".toByteArray(Charsets.UTF_8)

    suspend fun discover(
        udpPort: Int = DEFAULT_UDP_PORT,
        timeoutMs: Int = 1500,
    ): List<DiscoveredServer> = withContext(Dispatchers.IO) {
        val found = LinkedHashMap<String, DiscoveredServer>()
        val socket = DatagramSocket()
        try {
            socket.broadcast = true
            socket.soTimeout = 350

            val packet = DatagramPacket(
                PROBE_BYTES,
                PROBE_BYTES.size,
                InetAddress.getByName("255.255.255.255"),
                udpPort,
            )
            runCatching { socket.send(packet) }

            val deadline = System.currentTimeMillis() + timeoutMs
            val buffer = ByteArray(2048)
            while (System.currentTimeMillis() < deadline) {
                val reply = DatagramPacket(buffer, buffer.size)
                try {
                    socket.receive(reply)
                    val host = reply.address?.hostAddress ?: continue
                    val text = String(reply.data, 0, reply.length, Charsets.UTF_8)
                    val parsed = RexApiParser.parseDiscoveryReply(host, text) ?: continue
                    found["${parsed.host}:${parsed.port}"] = parsed
                } catch (_: SocketTimeoutException) {
                    // Continue waiting until deadline elapses.
                }
            }
        } finally {
            socket.close()
        }
        found.values.toList()
    }
}

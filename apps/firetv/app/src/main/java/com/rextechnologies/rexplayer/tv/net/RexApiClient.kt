package com.rextechnologies.rexplayer.tv.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.HttpURLConnection
import java.net.URI
import java.net.URLEncoder

sealed class ApiOutcome<out T> {
    data class Ok<T>(val value: T) : ApiOutcome<T>()
    data class Err(val statusCode: Int, val message: String) : ApiOutcome<Nothing>()
}

class RexApiClient {

    suspend fun fetchInfo(baseUrl: String): ApiOutcome<ServerInfo> = withContext(Dispatchers.IO) {
        execute("GET", "$baseUrl/api/v1/info", null, null) { json ->
            RexApiParser.parseServerInfo(json)
        }
    }

    suspend fun pair(
        baseUrl: String,
        pin: String,
        deviceName: String,
    ): ApiOutcome<PairResult> = withContext(Dispatchers.IO) {
        val body = JSONObject()
            .put("pin", pin)
            .put("deviceName", deviceName)
            .put("deviceKind", "tv")
            .toString()
        execute("POST", "$baseUrl/api/v1/pair", null, body) { json ->
            RexApiParser.parsePairResult(json)
        }
    }

    suspend fun fetchState(baseUrl: String, token: String): ApiOutcome<RemoteStateSnapshot> = withContext(Dispatchers.IO) {
        execute("GET", "$baseUrl/api/v1/state", token, null) { json ->
            RexApiParser.parseState(json)
        }
    }

    suspend fun fetchLibrary(
        baseUrl: String,
        token: String,
        view: String = "All",
        folderId: String? = null,
        deviceId: String? = null,
        query: String? = null,
    ): ApiOutcome<LibraryBrowseResult> = withContext(Dispatchers.IO) {
        val url = StringBuilder("$baseUrl/api/v1/library?view=")
            .append(URLEncoder.encode(view, "UTF-8"))
        if (!folderId.isNullOrBlank()) {
            url.append("&folder=").append(URLEncoder.encode(folderId, "UTF-8"))
        }
        if (!deviceId.isNullOrBlank()) {
            url.append("&device=").append(URLEncoder.encode(deviceId, "UTF-8"))
        }
        if (!query.isNullOrBlank()) {
            url.append("&q=").append(URLEncoder.encode(query, "UTF-8"))
        }
        execute("GET", url.toString(), token, null) { json ->
            RexApiParser.parseLibraryBrowse(json)
        }
    }

    suspend fun sendCommand(
        baseUrl: String,
        token: String,
        action: String,
        itemId: String? = null,
        queueIndex: Int? = null,
        positionSeconds: Double? = null,
        outputTarget: String? = null,
        commandId: String? = null,
        libraryView: String? = null,
        surface: String? = null,
        enqueue: Boolean = false,
    ): ApiOutcome<Unit> = withContext(Dispatchers.IO) {
        val payload = JSONObject().put("action", action)
        if (itemId != null) payload.put("itemId", itemId)
        if (queueIndex != null) payload.put("queueIndex", queueIndex)
        if (positionSeconds != null) payload.put("positionSeconds", positionSeconds)
        if (outputTarget != null) payload.put("outputTarget", outputTarget)
        if (commandId != null) payload.put("commandId", commandId)
        if (libraryView != null) payload.put("libraryView", libraryView)
        if (surface != null) payload.put("surface", surface)
        if (enqueue) payload.put("enqueue", true)
        execute("POST", "$baseUrl/api/v1/command", token, payload.toString()) { }
    }

    suspend fun streamEvents(
        baseUrl: String,
        token: String,
        onEvent: (SseEvent) -> Unit,
        onConnectionChanged: (Boolean) -> Unit,
    ) = withContext(Dispatchers.IO) {
        var backoffMs = 800L
        while (currentCoroutineContext().isActive) {
            var conn: HttpURLConnection? = null
            try {
                conn = (URI("$baseUrl/api/v1/events").toURL().openConnection() as HttpURLConnection).apply {
                    requestMethod = "GET"
                    setRequestProperty("Authorization", "Bearer $token")
                    setRequestProperty("Accept", "text/event-stream")
                    connectTimeout = 4000
                    readTimeout = 30000
                }
                val code = conn.responseCode
                if (code == 401 || code == 403) {
                    onConnectionChanged(false)
                    onEvent(SseEvent("bye", "{\"reason\":\"revoked\"}"))
                    return@withContext
                }
                if (code !in 200..299) {
                    onConnectionChanged(false)
                    delay(backoffMs)
                    backoffMs = (backoffMs * 2).coerceAtMost(8000L)
                    continue
                }

                backoffMs = 800L
                onConnectionChanged(true)
                val parser = SseLineParser()
                BufferedReader(InputStreamReader(conn.inputStream, Charsets.UTF_8)).use { reader ->
                    while (currentCoroutineContext().isActive) {
                        val line = reader.readLine() ?: break
                        val event = parser.feedLine(line)
                        if (event != null) {
                            onEvent(event)
                            if (event.event == "bye") {
                                onConnectionChanged(false)
                                return@withContext
                            }
                        }
                    }
                }
            } catch (_: Exception) {
                onConnectionChanged(false)
            } finally {
                conn?.disconnect()
            }
            if (currentCoroutineContext().isActive) {
                delay(backoffMs)
                backoffMs = (backoffMs * 2).coerceAtMost(8000L)
            }
        }
    }

    fun mediaUrl(baseUrl: String, itemId: String, token: String): String {
        val encodedToken = URLEncoder.encode(token, "UTF-8")
        val encodedId = URLEncoder.encode(itemId, "UTF-8")
        return "$baseUrl/api/v1/media/$encodedId?token=$encodedToken"
    }

    fun subtitleUrl(baseUrl: String, itemId: String, token: String): String {
        val encodedToken = URLEncoder.encode(token, "UTF-8")
        val encodedId = URLEncoder.encode(itemId, "UTF-8")
        return "$baseUrl/api/v1/subtitles/$encodedId?token=$encodedToken"
    }

    private fun <T> execute(
        method: String,
        url: String,
        token: String?,
        body: String?,
        parse: (String) -> T,
    ): ApiOutcome<T> {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URI(url).toURL().openConnection() as HttpURLConnection).apply {
                requestMethod = method
                connectTimeout = 4000
                readTimeout = 6000
                if (token != null) {
                    setRequestProperty("Authorization", "Bearer $token")
                }
                if (body != null) {
                    doOutput = true
                    setRequestProperty("Content-Type", "application/json")
                    setRequestProperty("Origin", URI(url).let { "${it.scheme}://${it.authority}" })
                    outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
                }
            }
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val text = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            if (code in 200..299) {
                ApiOutcome.Ok(parse(text))
            } else {
                val msg = runCatching { JSONObject(text).optString("error", text) }.getOrDefault(text)
                ApiOutcome.Err(code, msg.ifBlank { "HTTP $code" })
            }
        } catch (ex: Exception) {
            ApiOutcome.Err(0, ex.message ?: "Network error")
        } finally {
            conn?.disconnect()
        }
    }
}

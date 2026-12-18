package com.rextechnologies.rexplayer.tv.net

import android.content.Context

data class SavedPairing(
    val baseUrl: String,
    val token: String,
    val serverName: String,
    val deviceId: String,
)

class PairingStore(context: Context) {
    private val prefs = context.getSharedPreferences("rexplayer_tv_pairing", Context.MODE_PRIVATE)

    fun load(): SavedPairing? {
        val baseUrl = prefs.getString("base_url", null) ?: return null
        val token = prefs.getString("token", null) ?: return null
        val serverName = prefs.getString("server_name", null) ?: "Rex Player"
        val deviceId = prefs.getString("device_id", null) ?: ""
        return SavedPairing(baseUrl, token, serverName, deviceId)
    }

    fun save(pairing: SavedPairing) {
        prefs.edit()
            .putString("base_url", pairing.baseUrl)
            .putString("token", pairing.token)
            .putString("server_name", pairing.serverName)
            .putString("device_id", pairing.deviceId)
            .apply()
    }

    fun clear() {
        prefs.edit().clear().apply()
    }
}

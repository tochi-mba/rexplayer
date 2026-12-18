package com.rextechnologies.rexplayer.tv.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Button
import androidx.tv.material3.ClickableSurfaceDefaults
import androidx.tv.material3.OutlinedButton
import androidx.tv.material3.Surface
import androidx.tv.material3.Text
import com.rextechnologies.rexplayer.tv.net.DiscoveredServer

@Composable
fun PairScreen(
    servers: List<DiscoveredServer>,
    selectedServerUrl: String,
    pin: String,
    isScanning: Boolean,
    isPairing: Boolean,
    statusMessage: String?,
    errorMessage: String?,
    onSelectServer: (String) -> Unit,
    onRescan: () -> Unit,
    onDigit: (Char) -> Unit,
    onBackspace: () -> Unit,
    onClearPin: () -> Unit,
    onPair: () -> Unit,
) {
    var manualAddress by remember(selectedServerUrl) { mutableStateOf(selectedServerUrl) }

    Row(
        modifier = Modifier
            .fillMaxSize()
            .background(RexTvColors.Background)
            .padding(horizontal = 44.dp, vertical = 32.dp),
        horizontalArrangement = Arrangement.spacedBy(32.dp),
    ) {
        Column(
            modifier = Modifier
                .weight(1.1f)
                .fillMaxSize(),
        ) {
            Text(
                text = "Rex Player for Fire TV",
                color = RexTvColors.Accent,
                fontSize = 28.sp,
                fontWeight = FontWeight.Bold,
            )
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "Pair directly over Wi-Fi with zero external servers. Open View -> TV and phone in Rex Player on your computer to see the 6-digit code.",
                color = RexTvColors.Muted,
                fontSize = 15.sp,
                lineHeight = 21.sp,
            )
            Spacer(modifier = Modifier.height(20.dp))

            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = if (isScanning) "Scanning local network..." else "Rex Player on this Wi-Fi",
                    color = RexTvColors.Text,
                    fontSize = 17.sp,
                    fontWeight = FontWeight.SemiBold,
                )
                OutlinedButton(onClick = onRescan, enabled = !isScanning) {
                    Text(if (isScanning) "Scanning" else "Refresh")
                }
            }

            Spacer(modifier = Modifier.height(12.dp))
            if (servers.isEmpty()) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .background(RexTvColors.Surface)
                        .border(1.dp, RexTvColors.Border, RoundedCornerShape(12.dp))
                        .padding(16.dp),
                ) {
                    Text(
                        text = "No computer answered yet. Turn on TV and phone in Rex Player, or enter its address below.",
                        color = RexTvColors.Muted,
                        fontSize = 14.sp,
                    )
                }
            } else {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    servers.forEach { server ->
                        val selected = selectedServerUrl == server.baseUrl
                        Surface(
                            onClick = { onSelectServer(server.baseUrl) },
                            colors = ClickableSurfaceDefaults.colors(
                                containerColor = if (selected) RexTvColors.SurfaceRaised else RexTvColors.Surface,
                                focusedContainerColor = RexTvColors.SurfaceRaised,
                            ),
                            shape = ClickableSurfaceDefaults.shape(RoundedCornerShape(12.dp)),
                            modifier = Modifier
                                .fillMaxWidth()
                                .border(
                                    width = if (selected) 2.dp else 1.dp,
                                    color = if (selected) RexTvColors.Accent else RexTvColors.Border,
                                    shape = RoundedCornerShape(12.dp),
                                ),
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 16.dp, vertical = 14.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column {
                                    Text(server.name, color = RexTvColors.Text, fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
                                    Text(server.baseUrl, color = RexTvColors.Muted, fontSize = 13.sp)
                                }
                                Text(
                                    text = if (selected) "Selected" else "Connect",
                                    color = if (selected) RexTvColors.Accent else RexTvColors.Muted,
                                    fontSize = 14.sp,
                                    fontWeight = FontWeight.Medium,
                                )
                            }
                        }
                    }
                }
            }

            Spacer(modifier = Modifier.height(20.dp))
            Text("Or enter host URL (for example http://192.168.1.24:45870)", color = RexTvColors.Muted, fontSize = 13.sp)
            Spacer(modifier = Modifier.height(8.dp))
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .clip(RoundedCornerShape(10.dp))
                        .background(RexTvColors.Surface)
                        .border(1.dp, RexTvColors.Border, RoundedCornerShape(10.dp))
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                ) {
                    BasicTextField(
                        value = manualAddress,
                        onValueChange = { manualAddress = it },
                        singleLine = true,
                        textStyle = TextStyle(color = RexTvColors.Text, fontSize = 15.sp),
                        cursorBrush = SolidColor(RexTvColors.Accent),
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedButton(
                    onClick = {
                        val normalized = normalizeUrl(manualAddress)
                        manualAddress = normalized
                        onSelectServer(normalized)
                    },
                ) {
                    Text("Use URL")
                }
            }

            if (!statusMessage.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(14.dp))
                Text(statusMessage, color = RexTvColors.Live, fontSize = 14.sp)
            }
            if (!errorMessage.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(10.dp))
                Text(errorMessage, color = RexTvColors.Error, fontSize = 14.sp, fontWeight = FontWeight.Medium)
            }
        }

        Column(
            modifier = Modifier
                .weight(0.9f)
                .clip(RoundedCornerShape(16.dp))
                .background(RexTvColors.Surface)
                .border(1.dp, RexTvColors.Border, RoundedCornerShape(16.dp))
                .padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Text("Enter 6-Digit Pairing Code", color = RexTvColors.Text, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
            Spacer(modifier = Modifier.height(16.dp))

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                for (i in 0 until 6) {
                    val ch = pin.getOrNull(i)?.toString() ?: ""
                    Box(
                        modifier = Modifier
                            .width(46.dp)
                            .height(58.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(RexTvColors.SurfaceRaised)
                            .border(
                                width = 1.5.dp,
                                color = if (i == pin.length) RexTvColors.Accent else RexTvColors.Border,
                                shape = RoundedCornerShape(10.dp),
                            ),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(
                            text = ch,
                            color = RexTvColors.Text,
                            fontSize = 24.sp,
                            fontWeight = FontWeight.Bold,
                            textAlign = TextAlign.Center,
                        )
                    }
                }
            }

            Spacer(modifier = Modifier.height(20.dp))
            val rows = listOf(
                listOf('1', '2', '3'),
                listOf('4', '5', '6'),
                listOf('7', '8', '9'),
            )
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                rows.forEach { row ->
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        row.forEach { digit ->
                            OutlinedButton(
                                onClick = { onDigit(digit) },
                                modifier = Modifier.width(86.dp),
                            ) {
                                Text(digit.toString(), fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                            }
                        }
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedButton(onClick = onClearPin, modifier = Modifier.width(86.dp)) {
                        Text("Clear")
                    }
                    OutlinedButton(onClick = { onDigit('0') }, modifier = Modifier.width(86.dp)) {
                        Text("0", fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                    }
                    OutlinedButton(onClick = onBackspace, modifier = Modifier.width(86.dp)) {
                        Text("Del")
                    }
                }
            }

            Spacer(modifier = Modifier.height(20.dp))
            Button(
                onClick = onPair,
                enabled = pin.length == 6 && selectedServerUrl.isNotBlank() && !isPairing,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(if (isPairing) "Pairing..." else "Pair with Rex Player", fontWeight = FontWeight.Bold)
            }
        }
    }
}

private fun normalizeUrl(raw: String): String {
    val trimmed = raw.trim().trimEnd('/')
    if (trimmed.isEmpty()) return ""
    val withScheme = if (trimmed.startsWith("http://") || trimmed.startsWith("https://")) trimmed else "http://$trimmed"
    return if (withScheme.substringAfter("://").contains(":")) withScheme else "$withScheme:45870"
}

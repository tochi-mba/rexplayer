package com.rextechnologies.rexplayer.tv.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Button
import androidx.tv.material3.ClickableSurfaceDefaults
import androidx.tv.material3.OutlinedButton
import androidx.tv.material3.Surface
import androidx.tv.material3.Text
import com.rextechnologies.rexplayer.tv.net.LibraryItemDto
import com.rextechnologies.rexplayer.tv.net.RemoteStateSnapshot

@Composable
fun MirrorHomeScreen(
    serverName: String,
    connected: Boolean,
    state: RemoteStateSnapshot,
    items: List<LibraryItemDto>,
    selectedSection: String,
    selectedFolderId: String?,
    onSelectSection: (String) -> Unit,
    onSelectFolder: (String?) -> Unit,
    onPlayItemOnTv: (String) -> Unit,
    onSendCommand: (String, Double?) -> Unit,
    onSetOutputTarget: (String) -> Unit,
    onOpenTvPlayer: () -> Unit,
    onPlayQueueIndex: (Int) -> Unit,
    onUnpair: () -> Unit,
) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(RexTvColors.Background)
            .padding(horizontal = 28.dp, vertical = 20.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column {
                Text(
                    text = serverName.ifBlank { state.hostName.ifBlank { "Rex Player" } },
                    color = RexTvColors.Text,
                    fontSize = 22.sp,
                    fontWeight = FontWeight.Bold,
                )
                Text(
                    text = if (connected) {
                        "Live mirror | Surface: ${state.activeSurface} | Output: ${state.outputTarget}"
                    } else {
                        "Reconnecting to desktop..."
                    },
                    color = if (connected) RexTvColors.Live else RexTvColors.Warning,
                    fontSize = 13.sp,
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutputChip("TV", state.outputTarget.startsWith("tv", ignoreCase = true)) { onSetOutputTarget("tv") }
                OutputChip("PC", state.outputTarget.equals("desktop", ignoreCase = true)) { onSetOutputTarget("desktop") }
                OutputChip("Both", state.outputTarget.equals("both", ignoreCase = true)) { onSetOutputTarget("both") }
                OutlinedButton(onClick = onUnpair) {
                    Text("Unpair")
                }
            }
        }

        Spacer(modifier = Modifier.height(16.dp))

        Row(
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            Column(
                modifier = Modifier
                    .width(220.dp)
                    .fillMaxHeight(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                val sections = listOf("Mirror", "Videos", "Songs", "Folders", "Up Next", "Devices")
                sections.forEach { section ->
                    val isSelected = selectedSection == section
                    Surface(
                        onClick = { onSelectSection(section) },
                        colors = ClickableSurfaceDefaults.colors(
                            containerColor = if (isSelected) RexTvColors.SurfaceRaised else RexTvColors.Surface,
                            focusedContainerColor = RexTvColors.SurfaceRaised,
                        ),
                        shape = ClickableSurfaceDefaults.shape(RoundedCornerShape(10.dp)),
                        modifier = Modifier
                            .fillMaxWidth()
                            .border(
                                width = if (isSelected) 2.dp else 1.dp,
                                color = if (isSelected) RexTvColors.Accent else RexTvColors.Border,
                                shape = RoundedCornerShape(10.dp),
                            ),
                    ) {
                        Text(
                            text = section,
                            color = if (isSelected) RexTvColors.Accent else RexTvColors.Text,
                            fontSize = 15.sp,
                            fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp),
                        )
                    }
                }
            }

            Column(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxHeight(),
            ) {
                NowPlayingBanner(
                    state = state,
                    onPlayPause = { onSendCommand("play-pause", null) },
                    onPrevious = { onSendCommand("previous", null) },
                    onNext = { onSendCommand("next", null) },
                    onOpenTvPlayer = onOpenTvPlayer,
                )

                Spacer(modifier = Modifier.height(14.dp))

                when (selectedSection) {
                    "Folders" -> FoldersPane(state, selectedFolderId, items, onSelectFolder, onPlayItemOnTv)
                    "Up Next" -> QueuePane(state, onPlayQueueIndex)
                    "Devices" -> DevicesPane(state)
                    else -> LibraryItemsPane(items, onPlayItemOnTv)
                }
            }
        }
    }
}

@Composable
private fun OutputChip(label: String, selected: Boolean, onClick: () -> Unit) {
    if (selected) {
        Button(onClick = onClick) {
            Text(label, fontWeight = FontWeight.Bold)
        }
    } else {
        OutlinedButton(onClick = onClick) {
            Text(label)
        }
    }
}

@Composable
private fun NowPlayingBanner(
    state: RemoteStateSnapshot,
    onPlayPause: () -> Unit,
    onPrevious: () -> Unit,
    onNext: () -> Unit,
    onOpenTvPlayer: () -> Unit,
) {
    val pb = state.playback
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .background(RexTvColors.Surface)
            .border(1.dp, RexTvColors.Border, RoundedCornerShape(14.dp))
            .padding(16.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = if (pb.title.isNotBlank()) pb.title else "Nothing playing on Rex Player",
                    color = RexTvColors.Text,
                    fontSize = 18.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Spacer(modifier = Modifier.height(4.dp))
                Text(
                    text = buildString {
                        append(pb.state)
                        if (!pb.artist.isNullOrBlank()) append(" | ${pb.artist}")
                        if (pb.durationSeconds > 0) {
                            append(" | ${formatSeconds(pb.positionSeconds)} / ${formatSeconds(pb.durationSeconds)}")
                        }
                    },
                    color = RexTvColors.Muted,
                    fontSize = 13.sp,
                )
                if (!pb.activeLyricLine.isNullOrBlank()) {
                    Spacer(modifier = Modifier.height(4.dp))
                    Text(pb.activeLyricLine, color = RexTvColors.Accent, fontSize = 13.sp, maxLines = 1)
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = onPrevious) { Text("Prev") }
                Button(onClick = onPlayPause) {
                    Text(if (pb.state.equals("Playing", ignoreCase = true)) "Pause" else "Play")
                }
                OutlinedButton(onClick = onNext) { Text("Next") }
                if (!pb.streamUrl.isNullOrBlank()) {
                    Button(onClick = onOpenTvPlayer) { Text("Watch on TV") }
                }
            }
        }
    }
}

@Composable
private fun LibraryItemsPane(
    items: List<LibraryItemDto>,
    onPlayItemOnTv: (String) -> Unit,
) {
    if (items.isEmpty()) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .clip(RoundedCornerShape(12.dp))
                .background(RexTvColors.Surface)
                .padding(24.dp),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                text = "No media items in this view yet. Add a watched folder in Rex Player or share a folder from your phone.",
                color = RexTvColors.Muted,
                fontSize = 15.sp,
            )
        }
        return
    }

    LazyColumn(
        verticalArrangement = Arrangement.spacedBy(8.dp),
        contentPadding = PaddingValues(bottom = 16.dp),
    ) {
        items(items, key = { it.itemId }) { item ->
            Surface(
                onClick = { onPlayItemOnTv(item.itemId) },
                colors = ClickableSurfaceDefaults.colors(
                    containerColor = RexTvColors.Surface,
                    focusedContainerColor = RexTvColors.SurfaceRaised,
                ),
                shape = ClickableSurfaceDefaults.shape(RoundedCornerShape(10.dp)),
                modifier = Modifier
                    .fillMaxWidth()
                    .border(
                        width = if (item.isPlaying) 2.dp else 1.dp,
                        color = if (item.isPlaying) RexTvColors.Accent else RexTvColors.Border,
                        shape = RoundedCornerShape(10.dp),
                    ),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(item.title, color = RexTvColors.Text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(
                            text = "${item.kind} | ${item.deviceName}" + if (item.subtitle.isNotBlank()) " | ${item.subtitle}" else "",
                            color = RexTvColors.Muted,
                            fontSize = 13.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                    Spacer(modifier = Modifier.width(12.dp))
                    Text(
                        text = item.durationSeconds?.let { formatSeconds(it) } ?: "Play on TV",
                        color = RexTvColors.Accent,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.Medium,
                    )
                }
            }
        }
    }
}

@Composable
private fun FoldersPane(
    state: RemoteStateSnapshot,
    selectedFolderId: String?,
    items: List<LibraryItemDto>,
    onSelectFolder: (String?) -> Unit,
    onPlayItemOnTv: (String) -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            state.watchedFolders.forEach { folder ->
                val active = folder.id == selectedFolderId
                if (active) {
                    Button(onClick = { onSelectFolder(null) }) {
                        Text("${folder.name} (${folder.itemCount})")
                    }
                } else {
                    OutlinedButton(onClick = { onSelectFolder(folder.id) }) {
                        Text("${folder.name} (${folder.itemCount}) - ${folder.deviceName}")
                    }
                }
            }
        }
        Spacer(modifier = Modifier.height(10.dp))
        LibraryItemsPane(items, onPlayItemOnTv)
    }
}

@Composable
private fun QueuePane(
    state: RemoteStateSnapshot,
    onPlayQueueIndex: (Int) -> Unit,
) {
    if (state.queue.isEmpty()) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .clip(RoundedCornerShape(12.dp))
                .background(RexTvColors.Surface)
                .padding(24.dp),
            contentAlignment = Alignment.Center,
        ) {
            Text("Up Next queue is empty.", color = RexTvColors.Muted, fontSize = 15.sp)
        }
        return
    }

    LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        items(state.queue, key = { "${it.index}_${it.itemId}" }) { q ->
            Surface(
                onClick = { onPlayQueueIndex(q.index) },
                colors = ClickableSurfaceDefaults.colors(
                    containerColor = RexTvColors.Surface,
                    focusedContainerColor = RexTvColors.SurfaceRaised,
                ),
                shape = ClickableSurfaceDefaults.shape(RoundedCornerShape(10.dp)),
                modifier = Modifier
                    .fillMaxWidth()
                    .border(
                        width = if (q.isCurrent) 2.dp else 1.dp,
                        color = if (q.isCurrent) RexTvColors.Accent else RexTvColors.Border,
                        shape = RoundedCornerShape(10.dp),
                    ),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text("${q.index + 1}. ${q.title}", color = RexTvColors.Text, fontSize = 15.sp, fontWeight = FontWeight.Medium)
                    Text(q.sourceDevice, color = RexTvColors.Muted, fontSize = 13.sp)
                }
            }
        }
    }
}

@Composable
private fun DevicesPane(state: RemoteStateSnapshot) {
    LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        items(state.connectedDevices, key = { it.id }) { d ->
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(10.dp))
                    .background(RexTvColors.Surface)
                    .border(1.dp, RexTvColors.Border, RoundedCornerShape(10.dp))
                    .padding(horizontal = 16.dp, vertical = 14.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column {
                    Text(d.name, color = RexTvColors.Text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                    Text("${d.kind} | Shared folders: ${d.sharedFolderCount}", color = RexTvColors.Muted, fontSize = 13.sp)
                }
                Text(
                    text = if (d.online) "Online" else "Paired",
                    color = if (d.online) RexTvColors.Live else RexTvColors.Muted,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.Medium,
                )
            }
        }
    }
}

internal fun formatSeconds(seconds: Double): String {
    val total = seconds.toInt().coerceAtLeast(0)
    val h = total / 3600
    val m = (total % 3600) / 60
    val s = total % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}

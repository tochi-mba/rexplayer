package com.rextechnologies.rexplayer.tv.ui

import android.net.Uri
import android.view.KeyEvent
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.ui.PlayerView
import androidx.tv.material3.Button
import androidx.tv.material3.OutlinedButton
import androidx.tv.material3.Text
import kotlinx.coroutines.delay

@Composable
fun TvPlayerScreen(
    title: String,
    subtitle: String?,
    mediaUrl: String,
    subtitleUrl: String?,
    playWhenReady: Boolean,
    targetPositionSeconds: Double?,
    onBack: () -> Unit,
    onPositionUpdate: (Double) -> Unit,
    onPlayPauseCommand: () -> Unit,
    onSeekCommand: (Double) -> Unit,
) {
    val context = LocalContext.current
    var hudVisible by remember { mutableStateOf(true) }
    var lastInteractionMs by remember { mutableLongStateOf(System.currentTimeMillis()) }
    var errorMessage by remember { mutableStateOf<String?>(null) }
    var isPlaying by remember { mutableStateOf(playWhenReady) }
    var currentPosSec by remember { mutableStateOf(0.0) }
    var durationSec by remember { mutableStateOf(0.0) }

    val exoPlayer = remember(context) {
        ExoPlayer.Builder(context).build()
    }

    DisposableEffect(exoPlayer) {
        val listener = object : Player.Listener {
            override fun onIsPlayingChanged(playing: Boolean) {
                isPlaying = playing
            }

            override fun onPlayerError(error: PlaybackException) {
                errorMessage = error.message ?: "Unable to play stream on Fire TV."
            }
        }
        exoPlayer.addListener(listener)
        onDispose {
            exoPlayer.removeListener(listener)
            exoPlayer.release()
        }
    }

    LaunchedEffect(mediaUrl, subtitleUrl) {
        errorMessage = null
        val builder = MediaItem.Builder().setUri(mediaUrl)
        if (!subtitleUrl.isNullOrBlank()) {
            val subConfig = MediaItem.SubtitleConfiguration.Builder(Uri.parse(subtitleUrl))
                .setMimeType(MimeTypes.TEXT_VTT)
                .setSelectionFlags(C.SELECTION_FLAG_DEFAULT)
                .build()
            builder.setSubtitleConfigurations(listOf(subConfig))
        }
        exoPlayer.setMediaItem(builder.build())
        exoPlayer.prepare()
    }

    LaunchedEffect(playWhenReady) {
        exoPlayer.playWhenReady = playWhenReady
    }

    LaunchedEffect(targetPositionSeconds) {
        if (targetPositionSeconds != null && targetPositionSeconds >= 0) {
            exoPlayer.seekTo((targetPositionSeconds * 1000.0).toLong())
        }
    }

    LaunchedEffect(exoPlayer) {
        while (true) {
            val pos = (exoPlayer.currentPosition.coerceAtLeast(0L)) / 1000.0
            val dur = (exoPlayer.duration.takeIf { it > 0 } ?: 0L) / 1000.0
            currentPosSec = pos
            durationSec = dur
            onPositionUpdate(pos)
            if (hudVisible && System.currentTimeMillis() - lastInteractionMs > 5000L && exoPlayer.isPlaying) {
                hudVisible = false
            }
            delay(500L)
        }
    }

    fun pokeHud() {
        hudVisible = true
        lastInteractionMs = System.currentTimeMillis()
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(RexTvColors.Background)
            .onPreviewKeyEvent { keyEvent ->
                if (keyEvent.nativeKeyEvent.action != KeyEvent.ACTION_DOWN) return@onPreviewKeyEvent false
                pokeHud()
                when (keyEvent.nativeKeyEvent.keyCode) {
                    KeyEvent.KEYCODE_BACK -> {
                        onBack()
                        true
                    }
                    KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE, KeyEvent.KEYCODE_DPAD_CENTER -> {
                        onPlayPauseCommand()
                        true
                    }
                    KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent.KEYCODE_MEDIA_FAST_FORWARD -> {
                        onSeekCommand((currentPosSec + 10.0).coerceAtMost(durationSec.takeIf { it > 0 } ?: Double.MAX_VALUE))
                        true
                    }
                    KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_MEDIA_REWIND -> {
                        onSeekCommand((currentPosSec - 10.0).coerceAtLeast(0.0))
                        true
                    }
                    else -> false
                }
            },
    ) {
        AndroidView(
            factory = { ctx ->
                PlayerView(ctx).apply {
                    player = exoPlayer
                    useController = false
                }
            },
            modifier = Modifier.fillMaxSize(),
        )

        if (!errorMessage.isNullOrBlank()) {
            Box(
                modifier = Modifier
                    .align(Alignment.Center)
                    .clip(RoundedCornerShape(14.dp))
                    .background(RexTvColors.Surface)
                    .padding(24.dp),
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(errorMessage ?: "", color = RexTvColors.Error, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                    Spacer(modifier = Modifier.height(12.dp))
                    Button(onClick = onBack) { Text("Back to Library") }
                }
            }
        }

        if (hudVisible) {
            Box(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth()
                    .background(RexTvColors.Background.copy(alpha = 0.86f))
                    .padding(horizontal = 32.dp, vertical = 20.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(title.ifBlank { "Rex Player TV" }, color = RexTvColors.Text, fontSize = 20.sp, fontWeight = FontWeight.Bold)
                        if (!subtitle.isNullOrBlank()) {
                            Text(subtitle, color = RexTvColors.Muted, fontSize = 14.sp)
                        }
                        Spacer(modifier = Modifier.height(4.dp))
                        Text(
                            text = "${formatSeconds(currentPosSec)} / ${formatSeconds(durationSec)}",
                            color = RexTvColors.Accent,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.Medium,
                        )
                    }

                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        OutlinedButton(onClick = { onSeekCommand((currentPosSec - 10.0).coerceAtLeast(0.0)) }) {
                            Text("-10s")
                        }
                        Button(onClick = onPlayPauseCommand) {
                            Text(if (isPlaying) "Pause" else "Play")
                        }
                        OutlinedButton(onClick = { onSeekCommand(currentPosSec + 10.0) }) {
                            Text("+10s")
                        }
                        OutlinedButton(onClick = onBack) {
                            Text("Back")
                        }
                    }
                }
            }
        }
    }
}

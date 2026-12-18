package com.rextechnologies.rexplayer.tv.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.PlatformTextStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.LineHeightStyle
import androidx.tv.material3.LocalTextStyle
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme

object RexTvColors {
    val Background = Color(0xFF0D1014)
    val Surface = Color(0xFF171C24)
    val SurfaceRaised = Color(0xFF202733)
    val Border = Color(0xFF2E3848)
    val Accent = Color(0xFF4FC3F7)
    val Live = Color(0xFF73E9A4)
    val Warning = Color(0xFFFFC857)
    val Error = Color(0xFFFF6B6B)
    val Text = Color(0xFFF2F5F8)
    val Muted = Color(0xFF9AA7B8)
}

private val RexDarkScheme = darkColorScheme(
    primary = RexTvColors.Accent,
    onPrimary = RexTvColors.Background,
    secondary = RexTvColors.Live,
    background = RexTvColors.Background,
    onBackground = RexTvColors.Text,
    surface = RexTvColors.Surface,
    onSurface = RexTvColors.Text,
)

private val CleanTextStyle = TextStyle(
    platformStyle = PlatformTextStyle(includeFontPadding = false),
    lineHeightStyle = LineHeightStyle(
        alignment = LineHeightStyle.Alignment.Center,
        trim = LineHeightStyle.Trim.Both,
    ),
)

@Composable
fun RexTvTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = RexDarkScheme) {
        CompositionLocalProvider(
            LocalTextStyle provides LocalTextStyle.current.merge(CleanTextStyle),
            content = content,
        )
    }
}

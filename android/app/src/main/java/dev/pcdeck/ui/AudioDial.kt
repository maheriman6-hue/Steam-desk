package dev.pcdeck.ui

import android.os.SystemClock
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import dev.pcdeck.domain.DialState
import kotlinx.coroutines.delay
import kotlin.math.atan2
import kotlin.math.roundToInt

@Composable
fun AudioDial(state: DialState, ready: Boolean, onDial: (Int?, Boolean, Boolean) -> Unit) {
    val onChange by rememberUpdatedState(onDial)
    LaunchedEffect(ready) {
        while (ready) {
            onChange(null, false, false)
            delay(1_300)
        }
    }
    val enabled = ready && state.available
    val fill = MaterialTheme.colorScheme.surfaceVariant
    val accent = MaterialTheme.colorScheme.primary
    val displayed = state.value?.roundToInt()?.coerceIn(0, 100) ?: 0
    Surface(color = MaterialTheme.colorScheme.surface, shape = RoundedCornerShape(18.dp)) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 14.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                DeckSymbol("volume", Modifier.size(20.dp), accent)
                Text("Audio", style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                TextButton(enabled = ready, onClick = { onChange(null, true, false) }) { Text("Switch") }
            }
            Box(
                Modifier.size(128.dp).pointerInput(enabled, state.mic) {
                    if (!enabled) return@pointerInput
                    var previous = 0.0
                    var accumulated = 0.0
                    var lastSent = 0L
                    fun angle(position: Offset) = atan2(
                        (position.y - size.height * .5).toDouble(), (position.x - size.width * .5).toDouble(),
                    ) * 180 / Math.PI
                    fun sendStep() {
                        val steps = (accumulated / 2.7).toInt().coerceIn(-20, 20)
                        if (steps != 0) {
                            accumulated -= steps * 2.7
                            onChange(steps, false, false)
                            lastSent = SystemClock.elapsedRealtime()
                        }
                    }
                    detectDragGestures(
                        onDragStart = { previous = angle(it); accumulated = 0.0 },
                        onDragEnd = { sendStep() },
                    ) { change, _ ->
                        val degrees = angle(change.position)
                        accumulated += (degrees - previous + 540) % 360 - 180
                        previous = degrees
                        if (SystemClock.elapsedRealtime() - lastSent >= 45) sendStep()
                        change.consume()
                    }
                },
                contentAlignment = Alignment.Center,
            ) {
                Canvas(Modifier.size(116.dp)) {
                    val stroke = 7.dp.toPx()
                    val radius = (size.minDimension - stroke) / 2
                    val origin = Offset(center.x - radius, center.y - radius)
                    val dimension = Size(radius * 2, radius * 2)
                    drawArc(fill, 135f, 270f, false, origin, dimension, style = Stroke(stroke, cap = StrokeCap.Round))
                    if (enabled && displayed > 0)
                        drawArc(accent, 135f, 270f * displayed / 100f, false, origin, dimension,
                            style = Stroke(stroke, cap = StrokeCap.Round))
                }
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(if (enabled) "$displayed%" else "—", style = MaterialTheme.typography.headlineMedium)
                    Text(if (state.muted == true) "Muted" else state.label, style = MaterialTheme.typography.labelMedium)
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                TextButton(enabled = enabled, onClick = { onChange(-2, false, false) }) { Text("−") }
                TextButton(enabled = enabled, onClick = { onChange(null, false, true) }) {
                    Text(if (state.muted == true) "Unmute" else "Mute")
                }
                TextButton(enabled = enabled, onClick = { onChange(2, false, false) }) { Text("+") }
            }
            Row(Modifier.pointerInput(ready, state.mic) {
                if (!ready) return@pointerInput
                var distance = 0f
                val threshold = 32.dp.toPx()
                detectHorizontalDragGestures(onDragStart = { distance = 0f }, onDragEnd = {
                    if ((distance < -threshold && !state.mic) || (distance > threshold && state.mic))
                        onChange(null, true, false)
                }) { change, amount -> distance += amount; change.consume() }
            }, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(selected = !state.mic, enabled = ready, onClick = { if (state.mic) onChange(null, true, false) },
                    label = { Text("Output") })
                FilterChip(selected = state.mic, enabled = ready, onClick = { if (!state.mic) onChange(null, true, false) },
                    label = { Text("Microphone") })
            }
        }
    }
}

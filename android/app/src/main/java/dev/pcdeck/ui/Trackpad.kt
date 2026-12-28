package dev.pcdeck.ui

import android.os.SystemClock
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import kotlin.math.abs
import kotlin.math.roundToInt
import kotlinx.coroutines.delay

internal data class PointerPacket(
    val kind: String, val x: Int = 0, val y: Int = 0, val button: String? = null, val shift: Boolean = false,
)

private enum class TouchMode(val label: String, val button: String?, val shift: Boolean = false) {
    Move("Move", null), Drag("Drag", "left"), Orbit("Orbit", "middle"), Pan("Pan", "middle", true),
}

@Composable
internal fun Trackpad(
    online: Boolean,
    supported: Boolean,
    onPointer: (PointerPacket) -> Boolean,
    onHaptic: (TrackpadPulse) -> Unit,
) {
    val enabled = online && supported
    val send by rememberUpdatedState(onPointer)
    val haptic by rememberUpdatedState(onHaptic)
    var mode by rememberSaveable { mutableStateOf(TouchMode.Move) }
    var holding by remember { mutableStateOf(false) }
    val density = LocalDensity.current.density
    DisposableEffect(Unit) { onDispose { send(PointerPacket("up")) } }
    LaunchedEffect(holding, enabled) {
        if (!enabled) holding = false
        while (holding && enabled) {
            delay(700)
            send(PointerPacket("keep"))
        }
    }

    val touch = Modifier
        .semantics { contentDescription = "Trackpad, " + mode.label + " mode" }
        .onKeyEvent { event ->
            if (!enabled || event.type != KeyEventType.KeyDown) false
            else when (event.key) {
                Key.DirectionLeft -> send(PointerPacket("move", x = -40, y = 0))
                Key.DirectionRight -> send(PointerPacket("move", x = 40, y = 0))
                Key.DirectionUp -> send(PointerPacket("move", x = 0, y = -40))
                Key.DirectionDown -> send(PointerPacket("move", x = 0, y = 40))
                Key.DirectionCenter, Key.Enter -> send(PointerPacket("click", button = "left"))
                Key.Menu -> send(PointerPacket("click", button = "right"))
                else -> false
            }
        }
        .pointerInput(enabled, mode, density) {
            if (enabled) trackTouches(mode, density, { send(it) }, { haptic(it) }, { holding = it })
        }
    val hint = when {
        !online -> "Connect to your PC to use the trackpad."
        !supported -> "Update the Windows receiver to use the trackpad."
        else -> "Tap to click. Slide two fingers to scroll."
    }
    val selectMode: (TouchMode) -> Unit = {
        mode = it
        haptic(TrackpadPulse.Click)
    }
    val click: (String) -> Unit = { button ->
        if (send(PointerPacket("click", button = button))) {
            haptic(if (button == "left") TrackpadPulse.Click else TrackpadPulse.SecondaryClick)
        }
    }

    BoxWithConstraints(Modifier.fillMaxSize()) {
        if (maxWidth >= 435.dp && maxWidth > maxHeight) {
            Row(Modifier.fillMaxSize(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                TouchSurface(touch.weight(1f).fillMaxSize())
                Column(
                    Modifier.width(150.dp).verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(7.dp),
                ) {
                    Text(hint, style = MaterialTheme.typography.bodySmall)
                    TouchMode.entries.toList().chunked(2).forEach { modes ->
                        ModeRow(modes, mode, enabled, selectMode)
                    }
                    MouseButtons(listOf("left", "right"), enabled, click)
                    MouseButtons(listOf("middle"), enabled, click)
                }
            }
        } else {
            Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(hint, style = MaterialTheme.typography.bodyMedium)
                ModeRow(TouchMode.entries.toList(), mode, enabled, selectMode)
                TouchSurface(touch.fillMaxWidth().weight(1f))
                MouseButtons(listOf("left", "middle", "right"), enabled, click)
            }
        }
    }
}

@Composable
private fun ModeRow(modes: List<TouchMode>, selected: TouchMode, enabled: Boolean, select: (TouchMode) -> Unit) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(5.dp)) {
        modes.forEach { mode ->
            FilterChip(
                selected = mode == selected, enabled = enabled,
                onClick = { select(mode) }, label = { Text(mode.label, maxLines = 1) },
            )
        }
    }
}

@Composable
private fun MouseButtons(buttons: List<String>, enabled: Boolean, click: (String) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(bottom = 4.dp), horizontalArrangement = Arrangement.spacedBy(5.dp)) {
        buttons.forEach { button ->
            OutlinedButton(
                modifier = Modifier.weight(1f).height(46.dp),
                contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = 4.dp),
                enabled = enabled, onClick = { click(button) },
            ) { Text(button.replaceFirstChar(Char::uppercaseChar), maxLines = 1) }
        }
    }
}

@Composable
private fun TouchSurface(modifier: Modifier) {
    val fill = MaterialTheme.colorScheme.surfaceVariant
    val dots = MaterialTheme.colorScheme.outline.copy(alpha = 0.42f)
    Surface(modifier, color = fill, shape = RoundedCornerShape(22.dp)) {
        Canvas(Modifier.fillMaxSize()) {
            val step = 24.dp.toPx()
            val countX = (size.width / step).toInt()
            val countY = (size.height / step).toInt()
            repeat(countX) { x ->
                repeat(countY) { y ->
                    drawCircle(dots, 0.8.dp.toPx(),
                        Offset((size.width - step * (countX - 1)) / 2 + x * step,
                            (size.height - step * (countY - 1)) / 2 + y * step))
                }
            }
        }
    }
}

private suspend fun PointerInputScope.trackTouches(
    mode: TouchMode,
    density: Float,
    send: (PointerPacket) -> Boolean,
    haptic: (TrackpadPulse) -> Unit,
    held: (Boolean) -> Unit,
) {
    awaitEachGesture {
        val first = awaitFirstDown()
        val slop = viewConfiguration.touchSlop
        var moved = false
        var twoFingers = false
        var pressed = false
        var finished = false
        var pending = Offset.Zero
        var distance = Offset.Zero
        var sinceTexture = 0f
        var lastSend = 0L

        fun flush() {
            val scale = if (twoFingers) 4f / density else 1.45f / density
            val x = if (twoFingers) detents(pending.x * scale) else (pending.x * scale).roundToInt().coerceIn(-512, 512)
            val y = if (twoFingers) detents(pending.y * scale) else (pending.y * scale).roundToInt().coerceIn(-512, 512)
            if (x == 0 && y == 0) return
            val sent = send(if (twoFingers) PointerPacket("scroll", x, -y) else PointerPacket("move", x, y))
            pending = if (sent) pending - Offset(x / scale, y / scale) else Offset.Zero
            lastSend = SystemClock.elapsedRealtime()
            if (!sent) return
            if (twoFingers) {
                haptic(TrackpadPulse.Scroll)
            } else if (pressed && (mode == TouchMode.Orbit || mode == TouchMode.Pan)) {
                sinceTexture += Offset(x.toFloat(), y.toFloat()).getDistance() / 1.45f
                val spacing = if (mode == TouchMode.Orbit) 44f else 65f
                if (sinceTexture >= spacing) {
                    sinceTexture %= spacing
                    haptic(if (mode == TouchMode.Orbit) TrackpadPulse.Orbit else TrackpadPulse.Pan)
                }
            }
        }

        try {
            do {
                val event = awaitPointerEvent()
                if (event.changes.any { it.isConsumed }) break
                val fingers = event.changes.filter { it.pressed }
                if (fingers.size >= 2 && !pressed && !twoFingers) {
                    twoFingers = true
                    pending = Offset.Zero
                    distance = Offset.Zero
                }
                val participants = if (twoFingers) fingers.take(2).takeIf { it.size == 2 }.orEmpty()
                    else fingers.filter { it.id == first.id }
                val delta = if (participants.isEmpty()) Offset.Zero else
                    participants.fold(Offset.Zero) { sum, change: PointerInputChange -> sum + change.positionChange() } /
                        participants.size.toFloat()
                if (!moved) {
                    distance += delta
                    if (distance.getDistance() > slop) {
                        moved = true
                        if (!twoFingers && mode.button != null) {
                            pressed = send(PointerPacket("down", button = mode.button, shift = mode.shift))
                            held(pressed)
                            if (pressed) haptic(TrackpadPulse.Grab)
                        }
                        pending = distance
                    }
                } else pending += delta
                if (moved && SystemClock.elapsedRealtime() - lastSend >= 32) flush()
                event.changes.forEach { it.consume() }
                if (fingers.isEmpty()) {
                    finished = true
                    if (moved) flush()
                    else if (event.changes.maxOf { it.uptimeMillis } - first.uptimeMillis < 350 &&
                        abs(distance.x) < slop && abs(distance.y) < slop) {
                        val button = if (twoFingers) "right" else "left"
                        if (send(PointerPacket("click", button = button))) {
                            haptic(if (twoFingers) TrackpadPulse.SecondaryClick else TrackpadPulse.Click)
                        }
                    }
                }
            } while (event.changes.any { it.pressed })
        } finally {
            if (pressed) {
                val released = send(PointerPacket("up"))
                held(false)
                if (finished && released) haptic(TrackpadPulse.Release)
            }
        }
    }
}

private fun detents(distance: Float): Int = (distance / 120f).toInt().coerceIn(-2, 2) * 120

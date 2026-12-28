package dev.pcdeck.ui

import android.graphics.BitmapFactory
import androidx.compose.foundation.Image
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import dev.pcdeck.data.Connection
import dev.pcdeck.data.DeckState
import dev.pcdeck.data.DeckViewModel

@Composable
internal fun DisplayScreen(state: DeckState, model: DeckViewModel) {
    var monitor by rememberSaveable { mutableStateOf(0) }
    var quality by rememberSaveable { mutableStateOf(55) }
    LaunchedEffect(monitor, quality, state.connection) {
        if (state.connection == Connection.Ready)
            model.startDisplay(monitor, 1280, quality)
    }
    DisposableEffect(Unit) { onDispose { model.stopDisplay() } }

    Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            (0..2).forEach { index ->
                FilterChip(
                    selected = monitor == index,
                    onClick = { monitor = index },
                    enabled = state.connection == Connection.Ready,
                    label = { Text("Screen ${index + 1}") },
                )
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            listOf(35 to "Fast", 55 to "Balanced", 75 to "Clear").forEach { (value, label) ->
                FilterChip(selected = quality == value, onClick = { quality = value },
                    enabled = state.connection == Connection.Ready, label = { Text(label) })
            }
        }
        if (state.connection != Connection.Ready) {
            Text("Connect to the Windows PC to start desktop streaming.")
        } else if (state.displayFrame == null) {
            Text("Waiting for the Windows desktop…")
        } else {
            val frame by rememberUpdatedState(state.displayFrame)
            val bitmap = remember(frame) {
                frame?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
            }
            if (bitmap != null) {
                BoxWithConstraints(Modifier.fillMaxWidth().weight(1f)) {
                    val surfaceWidth = maxWidth
                    val sendPointer = rememberUpdatedState<(PointerPacket) -> Boolean>(model::pointer)
                    Image(
                        bitmap = bitmap.asImageBitmap(),
                        contentDescription = "Streamed Windows desktop",
                        modifier = Modifier.fillMaxSize().pointerInput(surfaceWidth) {
                            val sender = sendPointer.value
                            detectTapGestures(
                                onTap = { sender(PointerPacket("click", button = "left")) },
                                onDoubleTap = {
                                    sender(PointerPacket("click", button = "left"))
                                    sender(PointerPacket("click", button = "left"))
                                },
                                onLongPress = { sender(PointerPacket("click", button = "right")) },
                            )
                        },
                    )
                }
            }
        }
        OutlinedButton(
            modifier = Modifier.fillMaxWidth(),
            enabled = state.connection == Connection.Ready,
            onClick = { model.stopDisplay() },
        ) { Text("Stop desktop stream") }
    }
}

@Composable
internal fun KeyboardScreen(state: DeckState, model: DeckViewModel) {
    var text by rememberSaveable { mutableStateOf("") }
    val enabled = state.connection == Connection.Ready
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Phone keyboard")
        OutlinedTextField(
            value = text,
            onValueChange = { text = it },
            modifier = Modifier.fillMaxWidth(),
            enabled = enabled,
            label = { Text("Text for the PC") },
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
            singleLine = false,
        )
        OutlinedButton(
            modifier = Modifier.fillMaxWidth(),
            enabled = enabled && text.isNotEmpty(),
            onClick = {
                if (model.sendKeyboardText(text)) text = ""
            },
        ) { Text("Type on PC") }

        val actions = listOf(
            "Copy" to listOf("CTRL", "C"),
            "Paste" to listOf("CTRL", "V"),
            "Select all" to listOf("CTRL", "A"),
            "Undo" to listOf("CTRL", "Z"),
            "Save" to listOf("CTRL", "S"),
            "Switch app" to listOf("ALT", "TAB"),
            "Enter" to listOf("ENTER"),
            "Escape" to listOf("ESC"),
            "Backspace" to listOf("BACKSPACE"),
            "Tab" to listOf("TAB"),
            "Run" to listOf("F5"),
        )
        Text("Keyboard shortcuts")
        actions.chunked(2).forEach { row ->
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                row.forEach { (label, keys) ->
                    OutlinedButton(
                        modifier = Modifier.weight(1f),
                        enabled = enabled,
                        onClick = { model.sendKeyboardKeys(keys) },
                    ) { Text(label) }
                }
            }
        }
    }
}

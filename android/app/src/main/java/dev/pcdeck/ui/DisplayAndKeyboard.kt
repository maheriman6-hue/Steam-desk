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
import androidx.compose.foundation.layout.padding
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
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.window.Dialog
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.ui.unit.dp
import dev.pcdeck.data.Connection
import dev.pcdeck.data.DeckState
import dev.pcdeck.data.DeckViewModel
import kotlin.math.roundToInt

@Composable
internal fun DisplayScreen(state: DeckState, model: DeckViewModel) {
    var monitor by rememberSaveable { mutableStateOf(0) }
    var quality by rememberSaveable { mutableStateOf(55) }
    var desktopText by rememberSaveable { mutableStateOf("") }
    val desktopTextFocus = remember { FocusRequester() }
    val keyboardController = LocalSoftwareKeyboardController.current
    LaunchedEffect(monitor, quality, state.connection) {
        if (state.connection == Connection.Ready)
            model.startDisplay(monitor, 1280, 720, quality)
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
                                onTap = {
                                    sender(PointerPacket("click", button = "left"))
                                },
                                onDoubleTap = {
                                    sender(PointerPacket("click", button = "left"))
                                    sender(PointerPacket("click", button = "left"))
                                },
                                onLongPress = { sender(PointerPacket("click", button = "right")) },
                            )
                        }.pointerInput(surfaceWidth) {
                            detectDragGestures(
                                onDrag = { _, drag -> 
                                    val x = (drag.x / density).roundToInt().coerceIn(-512, 512)
                                    val y = (drag.y / density).roundToInt().coerceIn(-512, 512)
                                    sendPointer.value(PointerPacket("move", x, y))
                                },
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
        if (state.textInputActive) {
            val keyboard = LocalSoftwareKeyboardController.current
            LaunchedEffect(state.textInputActive) { desktopTextFocus.requestFocus(); keyboard?.show() }
            Dialog(onDismissRequest = model::dismissTextInput) {
                androidx.compose.material3.Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(18.dp),
                ) {
                    Column(Modifier.fillMaxWidth().padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Text("Type on the PC", style = androidx.compose.material3.MaterialTheme.typography.titleMedium)
                        OutlinedTextField(
                            value = desktopText,
                            onValueChange = { next ->
                                if (next.length > desktopText.length)
                                    model.sendKeyboardText(next.removePrefix(desktopText))
                                else if (next.length < desktopText.length)
                                    repeat(desktopText.length - next.length) { model.sendKeyboardKeys(listOf("BACKSPACE")) }
                                desktopText = next
                            },
                            modifier = Modifier.fillMaxWidth().focusRequester(desktopTextFocus),
                            singleLine = true,
                            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                            keyboardActions = KeyboardActions(onSend = { model.dismissTextInput(); keyboard?.hide() }),
                        )
                        OutlinedButton(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = { model.dismissTextInput(); keyboard?.hide() },
                        ) { Text("Done") }
                    }
                }
            }
        }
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

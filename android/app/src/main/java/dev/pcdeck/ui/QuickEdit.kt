package dev.pcdeck.ui

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import dev.pcdeck.domain.DeckAction
import dev.pcdeck.domain.DeckKey
import dev.pcdeck.domain.Layout
import dev.pcdeck.domain.PhoneEdit

internal data class EditSlot(val slot: Int, val key: DeckKey?, val layout: Layout)

@Composable
internal fun QuickEdit(
    target: EditSlot,
    onClose: () -> Unit,
    onSave: (PhoneEdit) -> Boolean,
) {
    val layout = target.layout
    val key = target.key
    val profileId = layout.profile?.id ?: return
    val pageId = layout.page?.id ?: return
    var title by remember(target) { mutableStateOf(key?.title.orEmpty()) }
    var type by remember(target) { mutableStateOf("hotkey") }
    var value by remember(target) { mutableStateOf("") }
    var destination by remember(target) { mutableStateOf((target.slot + 1).toString()) }
    var source by remember(target) { mutableStateOf<DeckKey?>(null) }
    var menu by remember { mutableStateOf(false) }
    var confirmingRemove by remember { mutableStateOf(false) }
    val templates = remember(layout) { layout.profiles.flatMap { it.pages }.flatMap { it.keys }.distinctBy { it.id } }
    val media = linkedMapOf("play" to "Play / pause", "next" to "Next", "previous" to "Previous", "mute" to "Mute")
    var validation by remember { mutableStateOf<String?>(null) }

    fun submit(operation: String, action: DeckAction? = null, moveTo: Int? = null) {
        if (onSave(PhoneEdit(layout.revision, profileId, pageId, operation,
                target.slot, moveTo, key?.id, title.trim(), if (type == "copy") source?.id else null, action))) onClose()
    }

    AlertDialog(
        onDismissRequest = onClose,
        title = { Text(if (key == null) "Add button" else if (confirmingRemove) "Remove ${key.title}?" else "Edit button") },
        text = {
            if (confirmingRemove) {
                Text("The change will appear on the Windows deck.")
            } else Column(Modifier.heightIn(max = 410.dp).verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(9.dp)) {
                OutlinedTextField(title, { title = it.take(40) }, modifier = Modifier.fillMaxWidth(),
                    label = { Text("Button title") }, singleLine = true)
                if (key != null) {
                    OutlinedTextField(destination, { destination = it.filter(Char::isDigit).take(2) },
                        modifier = Modifier.fillMaxWidth(), label = { Text("Position (1–${layout.grid.cols * layout.grid.rows})") },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), singleLine = true)
                    Text("Change the action and icon in QuickDeck on Windows.", style = MaterialTheme.typography.bodySmall)
                    TextButton(onClick = { confirmingRemove = true }) { Text("Remove button") }
                } else {
                    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(5.dp)) {
                        mapOf("hotkey" to "Keys", "text" to "Text", "url" to "Website", "media" to "Media", "copy" to "Copy").forEach { (id, name) ->
                            FilterChip(selected = type == id, enabled = id != "copy" || templates.isNotEmpty(),
                                onClick = { type = id; value = ""; validation = null }, label = { Text(name) })
                        }
                    }
                    when (type) {
                        "copy", "media" -> {
                            OutlinedButton(onClick = { menu = true }) {
                                Text(if (type == "copy") source?.title ?: "Choose a PC button" else media[value] ?: "Choose a media action")
                            }
                            DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                                if (type == "copy") templates.forEach { template ->
                                    DropdownMenuItem(text = { Text(template.title) }, onClick = {
                                        source = template
                                        if (title.isBlank()) title = template.title
                                        menu = false
                                    })
                                }
                                else media.forEach { (id, name) ->
                                    DropdownMenuItem(text = { Text(name) }, onClick = {
                                        value = id
                                        if (title.isBlank()) title = name
                                        menu = false
                                    })
                                }
                            }
                        }
                        else -> OutlinedTextField(value, { value = it.take(if (type == "url") 1024 else 512) }, modifier = Modifier.fillMaxWidth(),
                            label = { Text(when (type) { "text" -> "Text to type"; "url" -> "Website URL"; else -> "Keys, e.g. CTRL + S" }) })
                    }
                }
                validation?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                if (confirmingRemove) { submit("remove"); return@TextButton }
                if (title.isBlank()) { validation = "Enter a button title."; return@TextButton }
                if (key != null) {
                    val slot = destination.toIntOrNull()?.minus(1)
                    if (slot == null || slot !in 0 until layout.grid.cols * layout.grid.rows) {
                        validation = "Enter a valid position."; return@TextButton
                    }
                    submit("update", moveTo = slot)
                } else {
                    val action = when (type) {
                        "hotkey" -> value.split('+', ',').map(String::trim).filter(String::isNotEmpty).takeIf { it.size in 1..8 }
                            ?.let { DeckAction("hotkey", keys = it.map(String::uppercase)) }
                        "text" -> value.takeIf { it.isNotEmpty() }?.let { DeckAction("text", text = it) }
                        "url" -> value.trim().takeIf { it.startsWith("https://", true) || it.startsWith("http://", true) }
                            ?.let { DeckAction("url", url = it) }
                        "media" -> media[value]?.let { DeckAction("media", command = value) }
                        else -> null
                    }
                    if (action == null && (type != "copy" || source == null)) {
                        validation = "Choose or enter an action."; return@TextButton
                    }
                    submit("add", action)
                }
            }) { Text(if (confirmingRemove) "Remove" else "Save") }
        },
        dismissButton = { TextButton(onClick = { if (confirmingRemove) confirmingRemove = false else onClose() }) { Text("Cancel") } },
    )
}

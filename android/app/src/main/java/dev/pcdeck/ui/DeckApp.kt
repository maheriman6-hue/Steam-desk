package dev.pcdeck.ui

import androidx.activity.compose.BackHandler
import android.graphics.BitmapFactory
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.Image
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.pcdeck.data.Connection
import dev.pcdeck.data.DeckState
import dev.pcdeck.data.DeckViewModel
import dev.pcdeck.domain.DeckKey
import dev.pcdeck.domain.Layout
import dev.pcdeck.domain.PairDetails
import dev.pcdeck.domain.SavedPc
import dev.pcdeck.domain.VolumeState
import dev.pcdeck.net.deckJson
import kotlin.math.roundToInt

private enum class Screen(val title: String, val glyph: String) {
    Deck("Deck", "▦"), Trackpad("Trackpad", "◎"), Connect("Connect", "◉"), Settings("Settings", "⚙")
}

@Composable
fun DeckApp(state: DeckState, model: DeckViewModel) {
    var screen by rememberSaveable { mutableStateOf(Screen.Deck) }
    var scanner by rememberSaveable { mutableStateOf(false) }
    var showDeckOnConnect by rememberSaveable { mutableStateOf(false) }
    val ready = state.connection == Connection.Ready
    val context = LocalContext.current
    val haptics = remember(context) { DeckHaptics(context) }

    fun scanned(raw: String) {
        scanner = false
        val details = runCatching { deckJson.decodeFromString<PairDetails>(raw.trim()) }.getOrNull()
        if (details == null || !details.validate()) model.notice("Scan a pairing code shown by PC Deck on Windows.")
        else {
            screen = Screen.Connect
            showDeckOnConnect = true
            model.pair(details)
        }
    }

    LaunchedEffect(ready, showDeckOnConnect) {
        if (ready && showDeckOnConnect) {
            screen = Screen.Deck
            showDeckOnConnect = false
        }
    }
    BackHandler(enabled = scanner || screen != Screen.Deck) {
        if (scanner) scanner = false else screen = Screen.Deck
    }
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        if (scanner) {
            Scanner(onCode = ::scanned, onBack = { scanner = false })
        } else {
            BoxWithConstraints(Modifier.fillMaxSize().safeDrawingPadding()) {
                val useRail = maxWidth >= 380.dp && maxWidth > maxHeight
                val spacing = if (useRail) 10.dp else 14.dp
                Row(Modifier.fillMaxSize()) {
                    if (useRail) {
                        NavigationRail(Modifier.fillMaxHeight()) {
                            Column(Modifier.verticalScroll(rememberScrollState())) {
                                Screen.entries.forEach { destination ->
                                    NavigationRailItem(
                                        selected = screen == destination, onClick = { screen = destination },
                                        icon = { Text(destination.glyph, style = MaterialTheme.typography.titleLarge) },
                                        label = { Text(destination.title, maxLines = 1) },
                                    )
                                }
                            }
                        }
                    }
                    Column(Modifier.weight(1f).fillMaxHeight()) {
                        Column(
                            Modifier.weight(1f).fillMaxWidth()
                                .then(if (screen == Screen.Trackpad) Modifier else Modifier.verticalScroll(rememberScrollState()))
                                .padding(if (useRail) 12.dp else 20.dp),
                            verticalArrangement = Arrangement.spacedBy(spacing),
                        ) {
                            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically) {
                                Text(
                                    if (screen == Screen.Deck) "PC Deck" else screen.title,
                                    style = if (useRail) MaterialTheme.typography.headlineSmall else MaterialTheme.typography.headlineLarge,
                                )
                                Text(connectionLabel(state.connection), style = MaterialTheme.typography.labelLarge,
                                    color = if (ready) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            state.notice?.let {
                                Text(it, color = MaterialTheme.colorScheme.secondary,
                                    maxLines = if (screen == Screen.Trackpad && useRail) 2 else Int.MAX_VALUE,
                                    overflow = TextOverflow.Ellipsis)
                            }
                            when (screen) {
                                Screen.Deck -> DeckScreen(state, model, haptics) { screen = Screen.Connect }
                                Screen.Trackpad -> Trackpad(ready, state.trackpadSupported, model::pointer) { pulse ->
                                    if (state.settings.haptics) haptics.trackpad(pulse)
                                }
                                Screen.Connect -> ConnectScreen(state, model, onScan = { scanner = true }, onSelect = {
                                    if (state.active?.deviceId != it.deviceId || !ready) {
                                        showDeckOnConnect = true
                                        model.selectPc(it)
                                    } else screen = Screen.Deck
                                })
                                Screen.Settings -> SettingsScreen(state, model, haptics)
                            }
                        }
                        if (!useRail) NavigationBar {
                            Screen.entries.forEach { destination ->
                                NavigationBarItem(selected = screen == destination, onClick = { screen = destination },
                                    icon = { Text(destination.glyph, style = MaterialTheme.typography.titleLarge) },
                                    label = { Text(destination.title) })
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun DeckScreen(state: DeckState, model: DeckViewModel, haptics: DeckHaptics, onConnect: () -> Unit) {
    val layout = state.layout
    val ready = state.connection == Connection.Ready
    var editMode by rememberSaveable { mutableStateOf(false) }
    var editing by remember(state.active?.deviceId, layout?.page?.id) { mutableStateOf<EditSlot?>(null) }
    editing?.let { target ->
        QuickEdit(target, onClose = { editing = null }, onSave = model::quickEdit)
    }
    if (layout == null) {
        Text(if (state.loaded) "Scan the code from your PC to load its deck." else "Loading your deck…")
        if (state.loaded) Button(onClick = onConnect) { Text("Connect to PC") }
        return
    }
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Text(layout.profile?.name ?: state.active?.name ?: "Windows PC", style = MaterialTheme.typography.titleLarge,
            modifier = Modifier.weight(1f))
        if (state.quickEditSupported) TextButton(enabled = ready && !state.editingInFlight, onClick = { editMode = !editMode }) {
            Text(if (editMode) "Done" else "Edit")
        }
    }
    if (!ready) Text("Shortcuts are disabled while the PC is offline.")
    if (layout.keys.isEmpty() && !editMode) Text("Choose Edit to add a button.")
    if (editMode) Text("Tap a slot to edit it. Changes are saved on Windows.")
    val activeProfile = layout.profile
    val activePage = layout.page
    if (activeProfile != null && activePage != null && activeProfile.pages.size > 1) {
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            activePage.parentId?.let { parent ->
                TextButton(enabled = ready, onClick = { model.openPage(parent) }) { Text("← Parent") }
            }
            activeProfile.pages.filter { it.parentId == activePage.parentId || it.parentId == activePage.id }.forEach { page ->
                FilterChip(selected = page.id == activePage.id, enabled = ready,
                    onClick = { if (page.id != activePage.id) model.openPage(page.id) }, label = { Text(page.name ?: "Home") })
            }
        }
    }
    val editable = editMode && state.quickEditSupported
    DeckGrid(layout, state.feedback, state.icons, state.live,
        ready && (!editable || !state.editingInFlight), editable, { slot, key ->
            editing = EditSlot(slot, key, layout)
        }) { key, gesture ->
        val sent = model.press(key.id, gesture)
        if (sent && gesture != "up" && state.settings.haptics)
            haptics.click()
        sent
    }
    AudioDial(state.dial, ready, model::dial)
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun DeckGrid(
    layout: Layout, feedback: Map<String, Boolean>, icons: Map<String, ByteArray>, live: Map<String, VolumeState>,
    ready: Boolean, editing: Boolean, onEdit: (Int, DeckKey?) -> Unit, onPress: (DeckKey, String) -> Boolean,
) {
    val grid = layout.grid
    val keys = remember(layout) { layout.keys.associateBy { it.slot } }
    val latestPress by rememberUpdatedState(onPress)
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val gap = 8.dp
        val total = grid.cols * grid.rows
        val columns = ((maxWidth + gap) / (58.dp + gap)).toInt().coerceIn(1, grid.cols)
        val keyWidth = ((maxWidth - gap * (columns - 1)) / columns).coerceAtMost(120.dp)
        val keyHeight = if (columns <= 5) keyWidth.coerceIn(58.dp, 96.dp) else 58.dp
        Column(verticalArrangement = Arrangement.spacedBy(gap)) {
            repeat((total + columns - 1) / columns) { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(gap)) {
                    repeat(minOf(columns, total - row * columns)) { col ->
                        val slot = row * columns + col
                        val key = keys[slot]
                        val background by animateColorAsState(
                            when (key?.let { feedback[it.id] }) {
                                true -> MaterialTheme.colorScheme.primaryContainer
                                false -> MaterialTheme.colorScheme.errorContainer
                                null -> if (key == null) MaterialTheme.colorScheme.surface else MaterialTheme.colorScheme.surfaceVariant
                            },
                            label = "Key status",
                        )
                        val interact = if (editing) {
                            Modifier.clickable(enabled = ready, onClickLabel = if (key == null) "Add button" else "Edit button",
                                onClick = { onEdit(slot, key) })
                        } else if (ready && key != null && key.actions.size > 1) {
                            val double = "double" in key.actions
                            val hold = "hold" in key.actions
                            val push = "down" in key.actions
                            Modifier.pointerInput(key.id, double, hold, push) {
                                detectTapGestures(
                                    onTap = { if (!push) latestPress(key, "tap") },
                                    onDoubleTap = if (double) { _ -> latestPress(key, "double") } else null,
                                    onLongPress = if (hold) { _ -> latestPress(key, "hold") } else null,
                                    onPress = {
                                        if (push && latestPress(key, "down")) {
                                            try { tryAwaitRelease() }
                                            finally { latestPress(key, "up") }
                                        }
                                    },
                                )
                            }.semantics { onClick(label = "Run shortcut") { latestPress(key, "tap") } }
                        } else if (key != null) {
                            Modifier.clickable(enabled = ready, onClick = { onPress(key, "tap") })
                        } else Modifier
                        Surface(
                            modifier = Modifier.size(keyWidth, keyHeight).clip(RoundedCornerShape(13.dp)).then(interact),
                            color = background,
                            shape = RoundedCornerShape(13.dp),
                        ) {
                            Column(
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.Center,
                                modifier = Modifier.padding(horizontal = 4.dp),
                            ) {
                                val icon = key?.icon
                                val png = if (icon?.startsWith("png:") == true) icons[icon.removePrefix("png:")] else null
                                val bitmap = remember(png) { png?.let { BitmapFactory.decodeByteArray(it, 0, it.size)?.asImageBitmap() } }
                                if (bitmap != null) Image(bitmap, contentDescription = null, modifier = Modifier.size(26.dp))
                                else Text(icon?.takeIf { it.isNotBlank() && !it.startsWith("png:") } ?: if (key == null) if (editing) "+" else "" else "◆",
                                    style = MaterialTheme.typography.titleMedium,
                                    color = MaterialTheme.colorScheme.primary, maxLines = 1)
                                if (key != null) {
                                    val audio = live[key.id]?.takeIf { key.actions["tap"]?.type == "volume" }
                                    Text(key.title, style = MaterialTheme.typography.labelSmall,
                                        textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                    if (audio != null && grid.cols <= 5) Text(
                                        if (audio.muted) "Muted" else audio.value.roundToInt().toString() + "%",
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 1,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ConnectScreen(state: DeckState, model: DeckViewModel, onScan: () -> Unit, onSelect: (SavedPc) -> Unit) {
    val busy = state.connection == Connection.Connecting || state.connection == Connection.Authenticating
    Text("On Windows, choose Pair over Wi-Fi or Pair over USB.")
    Button(onClick = onScan, enabled = !busy) { Text("Scan pairing code") }
    state.pcs.forEach { pc ->
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(pc.name, style = MaterialTheme.typography.titleMedium)
                Text(if (pc.usb || pc.host == "127.0.0.1") "USB" else "Wi-Fi", style = MaterialTheme.typography.bodySmall)
            }
            TextButton(enabled = !busy, onClick = { onSelect(pc) }) { Text("Connect") }
            TextButton(enabled = !busy, onClick = { model.forget(pc) }) { Text("Forget") }
        }
    }
}

@Composable
private fun SettingsScreen(state: DeckState, model: DeckViewModel, haptics: DeckHaptics) {
    val settings = state.settings
    SettingSwitch("Haptic feedback", settings.haptics) { model.preferences(settings.copy(haptics = it)) }
    TextButton(enabled = haptics.available, onClick = { haptics.click(test = true) }) { Text("Test vibration") }
    if (!haptics.available) Text("This device has no available vibration motor.")
    SettingSwitch("Keep screen awake", settings.keepAwake) { model.preferences(settings.copy(keepAwake = it)) }
    SettingSwitch("Use device brightness", settings.brightness == null) {
        model.preferences(settings.copy(brightness = if (it) null else 0.7f))
    }
    settings.brightness?.let { initial ->
        var brightness by remember { mutableStateOf(initial) }
        Text("App brightness")
        Slider(value = brightness, onValueChange = { brightness = it }, valueRange = 0.1f..1f,
            onValueChangeFinished = { model.preferences(settings.copy(brightness = brightness)) })
    }
}

@Composable
private fun SettingSwitch(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().height(50.dp), verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label)
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

private fun connectionLabel(connection: Connection): String = when (connection) {
    Connection.Ready -> "Connected"
    Connection.Connecting -> "Connecting"
    Connection.Authenticating -> "Authenticating"
    Connection.Disconnected -> "Offline"
}

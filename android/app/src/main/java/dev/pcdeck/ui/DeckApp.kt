package dev.pcdeck.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.spring
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.heightIn
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween

import androidx.compose.foundation.interaction.MutableInteractionSource

import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.window.Dialog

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
import androidx.compose.foundation.layout.ime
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
import androidx.compose.ui.res.stringResource
import dev.pcdeck.R
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.pcdeck.data.Connection
import dev.pcdeck.data.DeckState
import dev.pcdeck.data.DeckViewModel
import dev.pcdeck.domain.DeckKey
import dev.pcdeck.domain.Layout
import dev.pcdeck.domain.Preferences
import dev.pcdeck.QuickDeckBridge
import android.provider.Settings
import android.Manifest
import dev.pcdeck.domain.PairDetails
import dev.pcdeck.domain.SavedPc
import dev.pcdeck.domain.VolumeState
import dev.pcdeck.net.deckJson
import kotlin.math.roundToInt

private enum class Screen(val title: String) {
    Deck("Deck"), Trackpad("Trackpad"), Transfer("Transfer"), Connect("Connect"), Settings("Settings")
}

@Composable
fun DeckApp(state: DeckState, model: DeckViewModel) {
    var screen by rememberSaveable { mutableStateOf(Screen.Deck) }
    var scanner by rememberSaveable { mutableStateOf(false) }
    var showDeckOnConnect by rememberSaveable { mutableStateOf(false) }
    var editMode by rememberSaveable { mutableStateOf(false) }
    val ready = state.connection == Connection.Ready
    val context = LocalContext.current
    val haptics = remember(context) { DeckHaptics(context) }

    fun scanned(raw: String) {
        scanner = false
        val details = runCatching { deckJson.decodeFromString<PairDetails>(raw.trim()) }.getOrNull()
        if (details == null || !details.validate()) model.notice("Scan a pairing code shown by QuickDeck on Windows.")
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
                val density = androidx.compose.ui.platform.LocalDensity.current
                val keyboard = with(density) { WindowInsets.ime.getBottom(this).toDp() }
                val useRail = maxWidth >= 380.dp && maxWidth > maxHeight + keyboard
                val spacing = if (useRail) 6.dp else 14.dp
                val deckHeight = if (useRail) (maxHeight - 74.dp).coerceAtLeast(144.dp) else 540.dp
                Row(Modifier.fillMaxSize()) {
                    if (useRail) {
                        NavigationRail(Modifier.fillMaxHeight(), windowInsets = WindowInsets(0,0,0,0)) {
                            Column(Modifier.verticalScroll(rememberScrollState())) {
                                Screen.entries.forEach { destination ->
                                    NavigationRailItem(
                                        selected = screen == destination, onClick = { screen = destination },
                                        icon = { DeckSymbol(destination.title, Modifier.size(24.dp)) },
                                        label = { Text(destination.title, maxLines = 1) },
                                    )
                                }
                            }
                        }
                    }
                    Column(Modifier.weight(1f).fillMaxHeight()) {
                        Column(
                            Modifier.weight(1f).fillMaxWidth()
                                .then(if (screen == Screen.Trackpad) Modifier else Modifier.verticalScroll(
                                    androidx.compose.runtime.key(screen) { rememberScrollState() }))
                                .padding(horizontal = if (useRail) 12.dp else 16.dp, vertical = if (useRail) 6.dp else 14.dp),
                            verticalArrangement = Arrangement.spacedBy(spacing),
                        ) {
                            val activeName = state.active?.name ?: "User"
                            val breadcrumb = if (screen == Screen.Deck)
                                "$activeName.${state.layout?.page?.name ?: "Home"}"
                            else "$activeName.${screen.title}"
                            DeckHeader(stringResource(R.string.app_name),
                                connectionLabel(state.connection), ready, breadcrumb,
                                edit = screen == Screen.Deck && state.quickEditSupported,
                                editing = editMode,
                                editEnabled = !state.editingInFlight,
                                onEdit = { editMode = !editMode }) { screen = Screen.Connect }
                            state.notice?.let {
                                Text(it, color = MaterialTheme.colorScheme.secondary,
                                    maxLines = if (screen == Screen.Trackpad && useRail) 2 else Int.MAX_VALUE,
                                    overflow = TextOverflow.Ellipsis)
                            }
                            when (screen) {
                                Screen.Deck -> DeckScreen(state, model, haptics, useRail, deckHeight,
                                    editMode, onConnect = { screen = Screen.Connect })
                                Screen.Trackpad -> Trackpad(ready, state.trackpadSupported, model::pointer, { pulse ->
                                    if (state.settings.haptics) haptics.trackpad(pulse)
                                }, state.settings)
                                Screen.Transfer -> TransferScreen(model)
                                Screen.Connect -> ConnectScreen(state, model, onScan = { scanner = true }, onSelect = {
                                    if (state.active?.deviceId != it.deviceId || !ready) {
                                        showDeckOnConnect = true
                                        model.selectPc(it)
                                    } else screen = Screen.Deck
                                })
                                Screen.Settings -> SettingsScreen(state, model, haptics)
                            }
                        }
                        if (!useRail) NavigationBar(windowInsets = WindowInsets(0,0,0,0), tonalElevation = 0.dp) {
                            Screen.entries.forEach { destination ->
                                NavigationBarItem(selected = screen == destination, onClick = { screen = destination },
                                    icon = { DeckSymbol(destination.title, Modifier.size(24.dp)) },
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
private fun DeckScreen(state: DeckState, model: DeckViewModel, haptics: DeckHaptics, compact: Boolean,
    deckHeight: androidx.compose.ui.unit.Dp, editMode: Boolean, onConnect: () -> Unit) {
    val layout = state.layout
    val ready = state.connection == Connection.Ready
    var sensitivityOpen by rememberSaveable { mutableStateOf(false) }
    var sensitivity by remember(state.settings) { mutableStateOf(state.settings) }
    var editing by remember(state.active?.deviceId, layout?.page?.id) { mutableStateOf<EditSlot?>(null) }
    editing?.let { target ->
        QuickEdit(target, onClose = { editing = null }, onSave = model::quickEdit)
    }
    if (layout == null) {
        Panel {
            DeckSymbol("Connect", Modifier.size(44.dp), MaterialTheme.colorScheme.primary)
            Text(if (state.loaded) "Connect your PC" else "Loading your deck…", style = MaterialTheme.typography.headlineSmall)
            if (state.loaded) {
                Text("Open Receiver on Windows, choose Wi-Fi or USB, then scan the pairing code.",
                    color = MaterialTheme.colorScheme.onSurfaceVariant)
                Button(onClick = onConnect, modifier = Modifier.fillMaxWidth()) { Text("Connect to PC") }
            }
        }
        return
    }
    if (!ready) Text("Shortcuts are disabled while the PC is offline.")
    if (layout.keys.isEmpty() && !editMode && ready) Text(
        if (state.quickEditSupported) "Choose Edit to add your first key." else "Add a key on your PC.")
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
    DeckGrid(layout, state.feedback, state.icons, state.live, deckHeight, compact,
        ready && (!editable || !state.editingInFlight), editable, { slot, key ->
            editing = EditSlot(slot, key, layout)
        }) { key, gesture ->
        val sent = model.press(key.id, gesture)
        if (sent && gesture != "up" && state.settings.haptics)
            haptics.click()
        sent
    }
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(
            if (!editable && layout.keys.any { it.hasMenu() }) "Double-tap a ••• key for app shortcuts" else "",
            Modifier.weight(1f), style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        if (!compact) androidx.compose.material3.IconButton(
            modifier = Modifier.size(40.dp),
            onClick = { sensitivityOpen = !sensitivityOpen },
        ) { Text("⚙") }
    }
    if (!compact) {
        Box(
            Modifier.fillMaxWidth().height(if (sensitivityOpen && !compact) 180.dp else 300.dp),
        ) {
            Trackpad(ready, state.trackpadSupported, model::pointer, { pulse ->
                if (state.settings.haptics) haptics.trackpad(pulse)
            }, sensitivity)
        }
        if (sensitivityOpen && !compact) SensitivityPanel(sensitivity,
            onChange = { sensitivity = it },
            onRelease = { model.preferences(sensitivity) },
            onReset = {
                sensitivity = sensitivity.copy(cursorSpeed = 1f, scrollSpeed = 1f,
                    acceleration = 0f, smoothing = 1f, tapTime = 1f)
                model.preferences(sensitivity)
            })
    }
}

@Composable
private fun SensitivityPanel(settings: Preferences, onChange: (Preferences) -> Unit,
    onRelease: () -> Unit, onReset: () -> Unit) {
    val rows = listOf(
        "Cursor speed" to (settings.cursorSpeed to 0.5f..2.5f),
        "Scroll speed" to (settings.scrollSpeed to 0.25f..3f),
        "Acceleration" to (settings.acceleration to 0f..1f),
        "Smoothing" to (settings.smoothing to 0f..2f),
        "Tap time" to (settings.tapTime to 0.5f..1.5f),
    )
    Column(Modifier.verticalScroll(rememberScrollState())) {
        Panel {
            rows.forEach { (name, pair) ->
                val (value, range) = pair
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    Text(name, Modifier.weight(1f), style = MaterialTheme.typography.bodySmall)
                    Slider(
                        value = value, onValueChange = { next ->
                            onChange(when (name) {
                                "Cursor speed" -> settings.copy(cursorSpeed = next)
                                "Scroll speed" -> settings.copy(scrollSpeed = next)
                                "Acceleration" -> settings.copy(acceleration = next)
                                "Smoothing" -> settings.copy(smoothing = next)
                                else -> settings.copy(tapTime = next)
                            })
                        },
                        onValueChangeFinished = onRelease,
                        valueRange = range,
                        modifier = Modifier.weight(2f),
                    )
                    Text("${(value * 100).roundToInt()}%", style = MaterialTheme.typography.labelSmall)
                }
            }
            TextButton(onClick = onReset) { Text("Reset") }
        }
    }
}

@Composable
private fun KeyGuide(layout: Layout, icons: Map<String, ByteArray>, live: Map<String, VolumeState>, close: () -> Unit) {
    Dialog(onDismissRequest = close) {
        Panel {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Key guide", Modifier.weight(1f), style = MaterialTheme.typography.titleLarge)
                TextButton(onClick = close) { Text("Done") }
            }
            Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp)) {
                layout.keys.sortedBy { it.slot }.forEach { key ->
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        Box(Modifier.size(48.dp)) {
                            TileFace(key, key.icon?.removePrefix("png:")?.let { icons[it] }, key.hasMenu(), false, live[key.id])
                        }
                        Column(Modifier.weight(1f)) {
                            Text(key.title, style = MaterialTheme.typography.titleMedium)
                            val hints = buildList {
                                add("Key " + (key.slot + 1))
                                if (key.hasMenu()) add("Double-tap for shortcuts")
                                else if ("double" in key.actions) add("Double-tap")
                                if ("hold" in key.actions || "down" in key.actions) add("Hold")
                                if (key.actions["tap"]?.type == "routine") add(key.actions["tap"]?.steps?.size.toString() + " apps")
                                live[key.id]?.let { add(if (it.muted) "Muted" else it.value.roundToInt().toString() + "%") }
                            }
                            Text(hints.joinToString("  ·  "), style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }
    }
}

private fun DeckKey.hasMenu() = menu?.lines?.isNotEmpty() == true && "double" !in actions && "down" !in actions

@Composable
private fun CommandPanel(app: DeckKey, feedback: Boolean?, close: () -> Unit, run: (String) -> Boolean) {
    val menu = app.menu ?: return
    val plan = remember(menu.lines) { arrangeCommands(menu.lines) }
    var hint by remember(app.id) { mutableStateOf<String?>(null) }
    Dialog(onDismissRequest = close, properties = androidx.compose.ui.window.DialogProperties(
        usePlatformDefaultWidth = false, decorFitsSystemWindows = false
    )) {
        var visible by remember { mutableStateOf(false) }
        LaunchedEffect(Unit) { visible = true }
        val entry = animateFloatAsState(if (visible) 1f else 0f, tween(145), label = "App shortcuts")
        BoxWithConstraints(Modifier.fillMaxSize().safeDrawingPadding().padding(6.dp), contentAlignment = Alignment.Center) {
            val wide = maxWidth > maxHeight
            val colors = MaterialTheme.colorScheme
            val info = if (feedback == false) "Check the active window on your PC."
                else hint ?: "Keep ${menu.process} in front on your PC."
            Surface(Modifier.widthIn(max = if (wide) 1040.dp else 580.dp).fillMaxWidth().graphicsLayer {
                alpha = entry.value
                translationY = (1 - entry.value) * 12.dp.toPx()
            }, shape = RoundedCornerShape(24.dp), tonalElevation = 5.dp) {
                Column(Modifier.padding(horizontal = 10.dp, vertical = 6.dp)) {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f).padding(start = 4.dp)) {
                            Text(app.title, style = MaterialTheme.typography.titleMedium,
                                maxLines = 1, overflow = TextOverflow.Ellipsis)
                            if (wide) Text(info, style = MaterialTheme.typography.labelSmall, maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                color = if (feedback == false) colors.error else colors.onSurfaceVariant)
                        }
                        TextButton(onClick = { if (run("tap")) close() }) { Text("Open") }
                        TextButton(onClick = close) { Text("Done") }
                    }
                    if (!wide) Text(info, Modifier.padding(horizontal = 4.dp, vertical = 2.dp),
                        style = MaterialTheme.typography.bodySmall, maxLines = 2, overflow = TextOverflow.Ellipsis,
                        color = if (feedback == false) colors.error else colors.onSurfaceVariant)
                    CommandGrid(plan, wide, onRun = { command ->
                        hint = command.label + "  ·  " + command.chord
                        run("m" + command.index)
                    }, onInspect = { hint = it.label + "  ·  " + it.chord })
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun CommandGrid(plan: CommandLayout, wide: Boolean, onRun: (AppCommand) -> Unit, onInspect: (AppCommand) -> Unit) {
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val gap = if (wide) 5.dp else 6.dp
        val rowCount = if (wide) plan.landscape.size else plan.portrait.sumOf { (it.items.size + 3) / 4 }
        val fontScale = androidx.compose.ui.platform.LocalDensity.current.fontScale
        val headings = if (wide) 0.dp else (18.dp * fontScale + 5.dp) * plan.portrait.size
        val available = (maxHeight - headings - gap * rowCount) / rowCount.coerceAtLeast(1)
        val minimum = (30.dp + 17.dp * fontScale).coerceAtLeast(48.dp)
        val height = available.coerceAtMost(if (wide) 92.dp else 106.dp).coerceAtLeast(minimum)
        val colors = MaterialTheme.colorScheme
        Column(Modifier.verticalScroll(rememberScrollState())) {
            @Composable
            fun TileRow(cells: List<AppCommand?>) {
                Row(Modifier.fillMaxWidth().padding(bottom = gap), verticalAlignment = Alignment.CenterVertically) {
                    cells.forEachIndexed { position, item ->
                        if (position > 0) Spacer(Modifier.width(if (wide && position in 2..3) 12.dp else gap))
                        if (item == null) Spacer(Modifier.weight(1f))
                        else {
                            val source = remember(item.index) { MutableInteractionSource() }
                            val pressed by source.collectIsPressedAsState()
                            val scale = animateFloatAsState(if (pressed) .94f else 1f, tween(85), label = "Command")
                            val shape = RoundedCornerShape(13.dp)
                            Surface(Modifier.weight(1f).height(height).graphicsLayer {
                                scaleX = scale.value
                                scaleY = scale.value
                            }.clip(shape).semantics { contentDescription = item.label + ", " + item.chord }
                                .combinedClickable(interactionSource = source, indication = LocalIndication.current,
                                    role = Role.Button, onClick = { onRun(item) }, onLongClickLabel = "Show shortcut",
                                    onLongClick = { onInspect(item) }),
                                shape = shape, color = if (pressed) colors.primaryContainer else colors.surfaceVariant) {
                                Column(Modifier.padding(horizontal = 2.dp).clearAndSetSemantics {},
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                    verticalArrangement = Arrangement.spacedBy(2.dp, Alignment.CenterVertically)) {
                                    CommandIcon(item)
                                    Text(item.shortLabel, style = MaterialTheme.typography.labelSmall,
                                        textAlign = TextAlign.Center, maxLines = if (height >= 66.dp * fontScale) 2 else 1,
                                        overflow = TextOverflow.Ellipsis)
                                }
                            }
                        }
                    }
                }
            }
            if (wide) plan.landscape.forEach { TileRow(it) }
            else plan.portrait.forEach { section ->
                Text(section.name, Modifier.height(18.dp * fontScale + 5.dp).padding(start = 4.dp),
                    color = colors.onSurfaceVariant, style = MaterialTheme.typography.labelMedium)
                section.items.chunked(4).forEach { row -> TileRow(List(4) { row.getOrNull(it) }) }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun DeckGrid(
    layout: Layout, feedback: Map<String, Boolean>, icons: Map<String, ByteArray>, live: Map<String, VolumeState>,
    deckHeight: androidx.compose.ui.unit.Dp, landscape: Boolean,
    ready: Boolean, editing: Boolean, onEdit: (Int, DeckKey?) -> Unit, onPress: (DeckKey, String) -> Boolean,
) {
    val grid = layout.grid
    val keys = remember(layout) { layout.keys.associateBy { it.slot } }
    val latestPress by rememberUpdatedState(onPress)
    var selectedId by rememberSaveable(layout.revision, ready, editing) { mutableStateOf<String?>(null) }
    layout.keys.firstOrNull { it.id == selectedId && ready && !editing && it.hasMenu() }?.let { app ->
        CommandPanel(app, feedback[app.id], { selectedId = null }) { latestPress(app, it) }
    }
    BoxWithConstraints(Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
        val gap = if (grid.cols > 5) 6.dp else 8.dp
        val total = grid.cols * grid.rows
        val columns = ((maxWidth + gap) / (48.dp + gap)).toInt().coerceIn(1, grid.cols)
        val rows = (total + columns - 1) / columns
        val side = minOf((maxWidth - gap * (columns - 1)) / columns,
            ((deckHeight - gap * (rows - 1)) / rows).coerceAtLeast(48.dp), 148.dp)
        val columnGap = if (landscape && columns > 1)
            minOf(side * .41f, (maxWidth - side * columns) / (columns - 1)).coerceAtLeast(gap)
            else gap
        val shape = RoundedCornerShape((side * .19f).coerceIn(10.dp, 23.dp))
        Column(verticalArrangement = Arrangement.spacedBy(gap)) {
            repeat(rows) { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(columnGap)) {
                    repeat(minOf(columns, total - row * columns)) { col ->
                        val slot = row * columns + col
                        val key = keys[slot]
                        val menu = key?.hasMenu() == true
                        val source = remember { MutableInteractionSource() }
                        val pressed by source.collectIsPressedAsState()
                        var touched by remember(key?.id, editing, ready) { mutableStateOf(false) }
                        val down = pressed || touched
                        val scale = animateFloatAsState(if (down) .915f else 1f,
                            if (down) tween(64) else spring(dampingRatio = .68f, stiffness = 540f), label = "Key press")
                        val result = key?.let { feedback[it.id] }
                        val colors = MaterialTheme.colorScheme
                        val border by animateColorAsState(when {
                            result == false -> colors.error
                            down || result == true -> colors.primary
                            editing -> colors.primary.copy(alpha = .58f)
                            key == null -> colors.outlineVariant
                            else -> colors.outline
                        }, tween(105), label = "Key outline")
                        val background by animateColorAsState(when {
                            down || result == true -> colors.primaryContainer
                            result == false -> colors.errorContainer
                            key == null -> colors.surface
                            else -> colors.surfaceVariant
                        }, tween(110), label = "Key fill")
                        val interact = if (editing) {
                            Modifier.clickable(interactionSource = source, indication = null, enabled = ready,
                                onClickLabel = if (key == null) "Add button" else "Edit button", onClick = { onEdit(slot, key) })
                        } else if (ready && key != null && (menu || key.actions.size > 1)) {
                            val double = menu || "double" in key.actions
                            val hold = "hold" in key.actions
                            val push = "down" in key.actions
                            Modifier.pointerInput(key, layout.revision, double, hold, push) {
                                detectTapGestures(
                                    onTap = { if (!push) latestPress(key, "tap") },
                                    onDoubleTap = if (double) { _ ->
                                        if (menu) selectedId = key.id else latestPress(key, "double")
                                    } else null,
                                    onLongPress = if (hold) { _ -> latestPress(key, "hold") } else null,
                                    onPress = {
                                        touched = true
                                        val held = push && latestPress(key, "down")
                                        try { tryAwaitRelease() }
                                        finally {
                                            touched = false
                                            if (held) latestPress(key, "up")
                                        }
                                    },
                                )
                            }.semantics {
                                onClick(label = "Run shortcut") { latestPress(key, "tap") }
                                if (menu) customActions = listOf(CustomAccessibilityAction("App shortcuts") {
                                    selectedId = key.id
                                    true
                                })
                            }
                        } else if (key != null) {
                            Modifier.clickable(interactionSource = source, indication = null, enabled = ready,
                                onClick = { onPress(key, "tap") })
                        } else Modifier
                        Surface(
                            modifier = Modifier.size(side).graphicsLayer {
                                scaleX = scale.value
                                scaleY = scale.value
                                alpha = if (ready || key == null) 1f else .55f
                            }.clip(shape).semantics {
                                contentDescription = key?.title ?: "Empty key " + (slot + 1)
                                if (key != null || editing) role = Role.Button
                            }.then(interact),
                            color = background, shape = shape,
                            border = BorderStroke(if (result != null || down) 2.dp else 1.5.dp, border),
                        ) {
                            val png = key?.icon?.takeIf { it.startsWith("png:") }?.let { icons[it.removePrefix("png:")] }
                            androidx.compose.runtime.key(key?.id, key?.icon) {
                                TileFace(key, png, menu, editing,
                                    key?.takeIf { it.actions["tap"]?.type == "volume" }?.let { live[it.id] })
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
    Panel {
        Text("Pair a computer", style = MaterialTheme.typography.titleLarge)
        Text("On Windows, open Receiver and choose Pair over Wi-Fi or Pair over USB.",
            color = MaterialTheme.colorScheme.onSurfaceVariant)
        Button(onClick = onScan, enabled = !busy, modifier = Modifier.fillMaxWidth()) { Text("Scan pairing code") }
    }
    if (state.pcs.isNotEmpty()) Text("Saved computers", style = MaterialTheme.typography.titleMedium)
    state.pcs.forEach { pc ->
        Panel {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                DeckSymbol("Connect", Modifier.size(28.dp), MaterialTheme.colorScheme.primary)
                Column(Modifier.weight(1f)) {
                    Text(pc.name, style = MaterialTheme.typography.titleMedium)
                    Text(if (pc.usb || pc.host == "127.0.0.1") "USB" else "Wi-Fi",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                androidx.compose.material3.FilledTonalButton(enabled = !busy, onClick = { onSelect(pc) }) {
                    Text(if (state.connection == Connection.Ready && state.active?.deviceId == pc.deviceId) "Open deck" else "Connect")
                }
                TextButton(enabled = !busy, onClick = { model.forget(pc) }) { Text("Forget", color = MaterialTheme.colorScheme.error) }
            }
        }
    }
}

@Composable
private fun SettingsScreen(state: DeckState, model: DeckViewModel, haptics: DeckHaptics) {
    val settings = state.settings
    val context = LocalContext.current
    val readLogs = context.checkSelfPermission(Manifest.permission.READ_LOGS) ==
        android.content.pm.PackageManager.PERMISSION_GRANTED
    val overlay = Settings.canDrawOverlays(context)
    val backgroundStatus = when {
        !settings.backgroundCopy -> "Off"
        !readLogs || !overlay -> "Needs setup"
        QuickDeckBridge.logReaderRunning -> "On"
        else -> "Open QuickDeck once"
    }
    Panel {
        Text("Touch", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
        SettingSwitch("Haptic feedback", settings.haptics) { model.preferences(settings.copy(haptics = it)) }
        if (haptics.available) TextButton(onClick = { haptics.click(test = true) }) { Text("Test vibration") }
        else Text("This device has no available vibration motor.")
    }
    Panel {
        Text("Clipboard", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
        SettingSwitch("Copy in background", settings.backgroundCopy) {
            model.preferences(settings.copy(backgroundCopy = it))
            if (it) QuickDeckBridge.startLogReader(context)
            else QuickDeckBridge.stopLogReader(context)
        }
        Text(backgroundStatus, style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
    Panel {
        Text("Display", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
        SettingSwitch("Keep screen awake", settings.keepAwake) { model.preferences(settings.copy(keepAwake = it)) }
        SettingSwitch("Use device brightness", settings.brightness == null) {
            model.preferences(settings.copy(brightness = if (it) null else 0.7f))
        }
        settings.brightness?.let { initial ->
            var brightness by remember { mutableStateOf(initial) }
            Text("App brightness   " + (brightness * 100).roundToInt() + "%")
            Slider(value = brightness, onValueChange = { brightness = it }, valueRange = 0.1f..1f,
                onValueChangeFinished = { model.preferences(settings.copy(brightness = brightness)) })
        }
    }
}

@Composable
private fun SettingSwitch(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().heightIn(min = 50.dp), verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

private fun connectionLabel(connection: Connection): String = when (connection) {
    Connection.Ready -> "Connected"
    Connection.Connecting -> "Connecting"
    Connection.Authenticating -> "Authenticating"
    Connection.Disconnected -> "Offline"
}

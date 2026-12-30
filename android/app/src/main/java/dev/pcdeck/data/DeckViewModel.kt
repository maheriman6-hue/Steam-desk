package dev.pcdeck.data

import android.app.Application
import android.os.Build
import android.content.ClipData
import android.content.ClipboardManager
import android.net.Uri
import android.os.Environment
import android.provider.MediaStore
import androidx.documentfile.provider.DocumentFile
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import dev.pcdeck.domain.DialState
import dev.pcdeck.domain.VolumeState
import dev.pcdeck.domain.Layout
import dev.pcdeck.domain.PairDetails
import dev.pcdeck.domain.Preferences
import dev.pcdeck.domain.PhoneEdit
import dev.pcdeck.ui.PointerPacket
import kotlinx.serialization.json.encodeToJsonElement
import dev.pcdeck.domain.SavedPc
import dev.pcdeck.QuickDeckBridge
import dev.pcdeck.net.Envelope
import dev.pcdeck.net.Transport
import dev.pcdeck.net.deckJson
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.decodeFromJsonElement
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import java.io.File
import java.io.OutputStream
import java.util.UUID
import android.util.Base64
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import javax.net.ssl.SSLHandshakeException

enum class Connection { Disconnected, Connecting, Authenticating, Ready }

data class DeckState(
    val loaded: Boolean = false,
    val pcs: List<SavedPc> = emptyList(),
    val active: SavedPc? = null,
    val connection: Connection = Connection.Disconnected,
    val layout: Layout? = null,
    val settings: Preferences = Preferences(),
    val trackpadSupported: Boolean = false,
    val quickEditSupported: Boolean = false,
    val editingInFlight: Boolean = false,
    val feedback: Map<String, Boolean> = emptyMap(),
    val live: Map<String, VolumeState> = emptyMap(),
    val dial: DialState = DialState(),
    val icons: Map<String, ByteArray> = emptyMap(),
    val textInputActive: Boolean = false,
    val inputFocusCount: Int = 0,
    val initialInputFocus: Boolean = false,
    val notice: String? = null,
)

class DeckViewModel(application: Application) : AndroidViewModel(application) {
    private val storage = DeckStorage(application)
    private val mutable = MutableStateFlow(DeckState())
    val state = mutable.asStateFlow()
    private var transport: Transport? = null
    private var active: SavedPc? = null
    private var pairing: PairDetails? = null
    private var reconnect: Job? = null
    private var authenticationDeadline: Job? = null
    private var retryIndex = 0
    private var stableReset: Job? = null
    private var socketOpened = false
    private var addressIndex = 0
    private var connectedHost: String? = null
    private var currentEdit: String? = null
    private var welcomeRevision: Long? = null
    private var receivedRevision: Long? = null
    private var connectionGeneration = 0
    private val pendingInputs = mutableMapOf<String, String>()
    private val feedbackJobs = mutableMapOf<String, Job>()
    private val iconRequests = mutableMapOf<String, String>()
    private val incomingFiles = mutableMapOf<String, OutputStream>()
    private val incomingPendingUris = mutableMapOf<String, Uri>()
    private var iconFetch: Job? = null

    init {
        viewModelScope.launch {
            val loaded = runCatching { storage.load() }.getOrNull()
            mutable.update {
                it.copy(loaded = true, pcs = loaded?.first.orEmpty(), settings = loaded?.third ?: Preferences(),
                    notice = if (loaded == null) "Could not read saved QuickDeck settings." else null)
            }
            loaded?.first?.find { it.deviceId == loaded.second }?.let(::selectPc)
        }
    }

    fun selectPc(pc: SavedPc) {
        resetConnection()
        active = pc
        val generation = connectionGeneration
        mutable.update { it.copy(active = pc, layout = null, feedback = emptyMap(), notice = null) }
        viewModelScope.launch {
            persistPcs(pc.deviceId)
            val cached = runCatching { storage.readLayout(pc.deviceId) }.getOrNull()
            if (generation != connectionGeneration) return@launch
            mutable.update { it.copy(layout = cached) }
            connect()
        }
    }

    fun forget(pc: SavedPc) {
        if (active?.deviceId == pc.deviceId) {
            resetConnection()
            active = null
            mutable.update { it.copy(active = null, layout = null, feedback = emptyMap(), notice = null) }
        }
        mutable.update { it.copy(pcs = it.pcs.filterNot { item -> item.deviceId == pc.deviceId }) }
        viewModelScope.launch { persistPcs(active?.deviceId, pc.deviceId) }
        QuickDeckBridge.stopService(getApplication())
        pendingClipboard = null
    }

    fun pair(details: PairDetails) {
        if (!details.validate()) {
            notice("Scan a valid pairing code from the Windows receiver.")
            return
        }
        resetConnection()
        active = null
        pairing = details
        mutable.update { it.copy(active = null, layout = null, feedback = emptyMap(), notice = null) }
        connect()
    }

    fun reconnectPc() {
        val pc = active ?: return
        selectPc(pc)
    }

    fun disconnectPc() {
        resetConnection()
        active = null
        pendingClipboard = null
        mutable.update { it.copy(active = null, layout = null, feedback = emptyMap(), notice = null) }
        QuickDeckBridge.stopService(getApplication())
    }

    fun preferences(value: Preferences) {
        mutable.update { it.copy(settings = value) }
        viewModelScope.launch {
            if (runCatching { storage.savePreferences(value) }.isFailure) notice("Could not save preferences.")
        }

    }

    fun backgroundCopyEnabled(): Boolean = mutable.value.settings.backgroundCopy

    fun notice(value: String?) { mutable.update { it.copy(notice = value) } }
    private var pendingClipboard: String? = null
    fun sendClipboard(text: String): Boolean {
        val clean = text.take(100_000)
        if (clean.isEmpty()) return false
        if (active == null && pairing == null) {
            pendingClipboard = null
            return false
        }
        if (mutable.value.connection != Connection.Ready) {
            pendingClipboard = clean
            return false
        }
        if (send(Envelope(type = "clipboard.put", payload = buildJsonObject { put("text", clean) }))) {
            lastSyncedClipboard = clean
            pendingClipboard = null
            return true
        }
        pendingClipboard = clean
        return false
    }
    fun hasPendingClipboard(): Boolean = pendingClipboard != null

    fun receiveClipboard(text: String) {
        pendingClipboard = null
        val clipboard = getApplication<Application>().getSystemService(ClipboardManager::class.java)
        lastAppliedClipboard = text
        lastSyncedClipboard = text
        clipboard.setPrimaryClip(ClipData.newPlainText("QuickDeck", text))
    }

    fun sendFile(uri: Uri): Boolean {
        val app = getApplication<Application>()
        val document = DocumentFile.fromSingleUri(app, uri) ?: return false
        val name = document.name ?: "shared-file"
        val size = document.length()
        val transferId = UUID.randomUUID().toString()
        viewModelScope.launch(Dispatchers.IO) {
            val input = app.contentResolver.openInputStream(uri) ?: return@launch
            input.use {
                send(Envelope(type = "file.start", payload = buildJsonObject {
                    put("name", name); put("size", size); put("transferId", transferId)
                }))
                val buffer = ByteArray(48 * 1024)
                while (true) {
                    val count = input.read(buffer)
                    if (count <= 0) break
                    val data = Base64.encodeToString(buffer, 0, count, Base64.NO_WRAP)
                    send(Envelope(type = "file.chunk", payload = buildJsonObject {
                        put("transferId", transferId); put("data", data)
                    }))
                }
                send(Envelope(type = "file.end", payload = buildJsonObject { put("transferId", transferId) }))
            }
        }
        return true
    }

    fun requestPcFiles(): Boolean {
        if (mutable.value.connection != Connection.Ready) return false
        return send(Envelope(type = "file.request", payload = buildJsonObject {}))
    }
    fun dismissTextInput() { mutable.update { it.copy(textInputActive = false) } }
    fun dial(delta: Int? = null, push: Boolean = false, mute: Boolean = false) {
        if (mutable.value.connection != Connection.Ready) return
        send(Envelope(type = "dial", payload = buildJsonObject {
            put("dialId", "audio")
            if (delta != null) put("delta", delta.coerceIn(-20, 20))
            if (push) put("push", true)
            if (mute) put("mute", true)
        }))
    }

    fun press(keyId: String, gesture: String = "tap"): Boolean {
        if (mutable.value.connection != Connection.Ready || (gesture != "up" && pendingInputs.size >= 24))
            return false
        val request = Envelope(type = "input", payload = buildJsonObject {
            put("keyId", keyId)
            put("gesture", gesture)
            if (gesture.startsWith("m")) mutable.value.layout?.let { put("revision", it.revision) }
        })
        if (!send(request)) return false
        if (gesture == "up") return true
        pendingInputs[request.id] = keyId
        viewModelScope.launch {
            delay(25_000)
            pendingInputs.remove(request.id)?.let { flash(it, false) }
        }
        return true
    }

    private fun resetConnection() {
        connectionGeneration++
        silentReconnect = false
        reconnect?.cancel()
        retryIndex = 0
        addressIndex = 0
        connectedHost = null
        pairing = null
        disconnect()
    }

    private fun disconnect(preserveReady: Boolean = false) {
        authenticationDeadline?.cancel()
        stableReset?.cancel()
        welcomeRevision = null
        receivedRevision = null
        val previous = transport
        transport = null
        previous?.close()
        pendingInputs.clear()
        currentEdit = null
        iconRequests.clear()
        iconFetch?.cancel()
        mutable.update {
            it.copy(
                connection = if (preserveReady) it.connection else Connection.Disconnected,
                live = emptyMap(), dial = DialState(), editingInFlight = false,
                trackpadSupported = if (preserveReady) it.trackpadSupported else false,
                quickEditSupported = if (preserveReady) it.quickEditSupported else false,
                textInputActive = false,
            )
        }
    }

    internal fun pointer(packet: PointerPacket): Boolean {
        val state = mutable.value
        if (state.connection != Connection.Ready || !state.trackpadSupported) return false
        val socket = transport?.socket ?: return false
        if (packet.kind in setOf("move", "scroll") && socket.queueSize() > 12_000) return false
        return send(Envelope(type = "pointer", payload = buildJsonObject {
            put("kind", packet.kind)
            if (packet.kind == "move" || packet.kind == "scroll") {
                put("x", packet.x)
                put("y", packet.y)
            }
            packet.button?.let { put("button", it) }
            if (packet.shift) put("shift", true)
        }))
    }


    fun sendKeyboardText(text: String): Boolean {
        if (text.isEmpty() || mutable.value.connection != Connection.Ready) return false
        return text.chunked(512).all { part ->
            send(Envelope(type = "keyboard", payload = buildJsonObject { put("text", part) }))
        }
    }

    fun sendKeyboardKeys(keys: List<String>): Boolean {
        if (keys.isEmpty() || keys.size > 8 || mutable.value.connection != Connection.Ready) return false
        return send(Envelope(type = "keyboard", payload = buildJsonObject {
            put("keys", kotlinx.serialization.json.JsonArray(keys.map { kotlinx.serialization.json.JsonPrimitive(it) }))
        }))
    }

    fun releasePointer() { pointer(PointerPacket("up")) }

    fun quickEdit(edit: PhoneEdit): Boolean {
        val state = mutable.value
        if (state.connection != Connection.Ready || !state.quickEditSupported || currentEdit != null) return false
        val body = deckJson.encodeToJsonElement(edit) as JsonObject
        val request = Envelope(type = "deck.edit", payload = body)
        if (!send(request)) return false
        currentEdit = request.id
        mutable.update { it.copy(editingInFlight = true, notice = null) }
        viewModelScope.launch {
            delay(7_000)
            if (currentEdit != request.id) return@launch
            currentEdit = null
            mutable.update { it.copy(editingInFlight = false, notice = "No reply from Windows. The deck is refreshing.") }
            send(Envelope(type = "layout.get"))
        }
        return true
    }

    fun openPage(pageId: String) {
        if (mutable.value.connection != Connection.Ready) return
        send(Envelope(type = "page.open", payload = buildJsonObject { put("pageId", pageId) }))
    }

    private fun addresses(): List<String> {
        val details = pairing
        val pc = active
        val primary = details?.host ?: pc?.host ?: return emptyList()
        if (details?.usb == true || pc?.usb == true || primary == "127.0.0.1") return listOf(primary)
        val fallback = details?.fallbackHosts ?: pc?.fallbackHosts.orEmpty()
        return (listOf(primary) + fallback.take(7).filter { it.matches(Regex("[0-9.]{7,15}")) }).distinct()
    }

    private var silentReconnect = false

    private fun connect(silent: Boolean = false) {
        QuickDeckBridge.startService(getApplication())
        val pc = active
        val details = pairing
        val host = addresses().getOrNull(addressIndex) ?: return
        connectedHost = host
        socketOpened = false
        val port = details?.port ?: pc!!.port
        val fingerprint = details?.fingerprint ?: pc!!.fingerprint
        if (!silent || mutable.value.connection != Connection.Ready)
            mutable.update { it.copy(connection = Connection.Connecting) }
        try {
            transport = Transport(host, port, fingerprint, listener)
            val socket = transport?.socket
            authenticationDeadline?.cancel()
            authenticationDeadline = viewModelScope.launch {
                delay(if (details != null) 125_000L else 45_000L)
                    if (transport?.socket === socket &&
                        (mutable.value.connection != Connection.Ready ||
                            welcomeRevision == null || receivedRevision == null))
                        connectionLost("Connection timed out.", retry = details == null, silent = silentReconnect)
            }
        } catch (_: IllegalArgumentException) {
            connectionLost("Check the PC address and port.", retry = false)
        }
    }

    private val listener = object : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            viewModelScope.launch {
                if (transport?.socket !== webSocket) return@launch
                socketOpened = true
                if (!silentReconnect)
                    mutable.update { it.copy(connection = Connection.Authenticating) }
                val details = pairing
                if (details != null) {
                    send(Envelope(type = "pair.request", payload = buildJsonObject {
                        put("code", details.code)
                        put("deviceName", Build.MODEL.filterNot(Char::isISOControl).take(60).ifBlank { "Android" })
                    }))
                    notice("Approve pairing on the Windows PC.")
                } else active?.let { hello(webSocket, it) }
            }
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            viewModelScope.launch {
                if (transport?.socket !== webSocket) return@launch
                if (text.length > 256 * 1024) {
                    connectionLost("The PC returned an oversized message.", retry = false)
                    return@launch
                }
                val message = runCatching { deckJson.decodeFromString<Envelope>(text) }.getOrNull()
                if (message == null || message.v != 1) {
                    connectionLost("The PC returned an unsupported message.", retry = false)
                    return@launch
                }
                try {
                    receive(webSocket, message)
                } catch (_: IllegalArgumentException) {
                    if (transport?.socket === webSocket)
                        connectionLost("The PC returned an invalid message.", retry = false)
                }
            }
        }


        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            android.util.Log.w("QDSocket", "closing: $code $reason")
            webSocket.close(1000, null)
        }

        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
            viewModelScope.launch {
                if (transport?.socket === webSocket)
                    connectionLost("Connection to the PC closed.", retry = true, silent = true)
            }
        }

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            android.util.Log.w("QDSocket", "failure: queued=${webSocket.queueSize()}", t)
            viewModelScope.launch {
                if (transport?.socket !== webSocket) return@launch
                if (!socketOpened && addressIndex + 1 < addresses().size) {
                    disconnect(preserveReady = silentReconnect)
                    addressIndex++
                    connect(silent = silentReconnect)
                    return@launch
                }
                if (t is SSLHandshakeException)
                    connectionLost("The PC certificate did not match. Open pairing on the receiver and scan a new code.", retry = false)
                else connectionLost(if (connectedHost == "127.0.0.1")
                    "USB is disconnected. Plug in the cable and choose Pair over USB on the PC to restore the connection."
                    else "Cannot reach the PC. Check Wi-Fi and the receiver.", silent = true)
            }
        }
    }

    private suspend fun hello(socket: WebSocket, pc: SavedPc) {
        val token = withContext(Dispatchers.IO) {
            runCatching { TokenVault.open(pc.sealedToken, pc.deviceId) }.getOrNull()
        }
        if (transport?.socket !== socket) return
        if (token == null) {
            connectionLost("The saved device credential is unavailable. Pair again on the PC.", retry = false)
            return
        }
        send(Envelope(type = "hello", payload = buildJsonObject {
            put("deviceId", pc.deviceId)
            put("token", token)
            put("appVersion", "0.3.13")
        }))
    }

    private suspend fun receive(socket: WebSocket, message: Envelope) {
        val payload = message.payload
        when (message.type) {
            "clipboard" -> receiveClipboard(payload["text"]?.jsonPrimitive?.contentOrNull ?: return)
            "file.offer" -> {
                val id = payload["id"]?.jsonPrimitive?.contentOrNull ?: return
                val files = payload["files"]?.jsonArray ?: return
                files.forEachIndexed { index, _ ->
                    send(Envelope(type = "file.get", payload = buildJsonObject {
                        put("id", id); put("index", index)
                    }))
                }
            }
            "file.start" -> {
                val transfer = payload["transferId"]?.jsonPrimitive?.contentOrNull ?: return
                val name = payload["name"]?.jsonPrimitive?.contentOrNull ?: return
                val output = createDownload(name, transfer)
                if (output != null) incomingFiles[transfer] = output
            }
            "file.chunk" -> {
                val transfer = payload["transferId"]?.jsonPrimitive?.contentOrNull ?: return
                val data = payload["data"]?.jsonPrimitive?.contentOrNull ?: return
                incomingFiles[transfer]?.write(Base64.decode(data, Base64.NO_WRAP))
            }
            "file.end" -> {
                val transfer = payload["transferId"]?.jsonPrimitive?.contentOrNull ?: return
                incomingFiles.remove(transfer)?.close()
                incomingPendingUris.remove(transfer)?.let { uri ->
                    val values = android.content.ContentValues().apply {
                        put(MediaStore.Downloads.IS_PENDING, 0)
                    }
                    getApplication<Application>().contentResolver.update(uri, values, null, null)
                }
            }
            "input_focus" -> mutable.update {
                it.copy(
                    textInputActive = true,
                    inputFocusCount = it.inputFocusCount + 1,
                    initialInputFocus = payload["initial"]?.jsonPrimitive?.booleanOrNull == true,
                )
            }
            "input_blur" -> mutable.update { it.copy(textInputActive = false) }
            "pair.ok" -> {
                val details = pairing ?: return
                val id = payload["deviceId"]?.jsonPrimitive?.contentOrNull ?: return
                val token = payload["token"]?.jsonPrimitive?.contentOrNull ?: return
                val sealed = withContext(Dispatchers.IO) {
                    runCatching { TokenVault.seal(token, id) }.getOrNull()
                }
                if (transport?.socket !== socket) return
                if (sealed == null) {
                    connectionLost("Could not save pairing securely on this phone.", retry = false)
                    return
                }
                pairing = null
                val pc = SavedPc(id, connectedHost ?: details.host, details.port, details.fingerprint, details.name, sealed,
                    usb = details.usb, fallbackHosts = (listOf(details.host) + details.fallbackHosts).take(8))
                addressIndex = 0
                active = pc
                val replaced = mutable.value.pcs.find {
                    it.fingerprint.equals(pc.fingerprint, true) && (it.usb || it.host == "127.0.0.1") == pc.usb
                }
                mutable.update { it.copy(active = pc, pcs = it.pcs.filterNot { old -> old == replaced } + pc) }
                persistPcs(id, replaced?.deviceId)
                if (transport?.socket !== socket) return
                send(Envelope(type = "hello", payload = buildJsonObject {
                    put("deviceId", id)
                    put("token", token)
                    put("appVersion", "0.3.13")
                }))
            }
            "welcome" -> {
                silentReconnect = false
                welcomeRevision = payload["revision"]?.jsonPrimitive?.longOrNull ?: return
                mutable.update {
                    it.copy(trackpadSupported = payload["trackpad"]?.jsonPrimitive?.booleanOrNull == true,
                        quickEditSupported = payload["quickEdit"]?.jsonPrimitive?.booleanOrNull == true)
                }
                becomeReady()
            }
            "layout" -> {
                val layout = deckJson.decodeFromJsonElement<Layout>(payload)
                val previous = receivedRevision
                if (previous == null || layout.revision >= previous) {
                    receivedRevision = layout.revision
                    mutable.update { it.copy(layout = layout) }
                    becomeReady()
                    fetchIcons(layout)
                    val id = active?.deviceId
                    if (id != null) viewModelScope.launch { runCatching { storage.saveLayout(id, layout) } }
                }
            }
            "dial.state" -> {
                val dial = deckJson.decodeFromJsonElement<DialState>(payload)
                mutable.update { it.copy(dial = dial) }
            }
            "state" -> {
                val key = payload["keyId"]?.jsonPrimitive?.contentOrNull ?: return
                val value = deckJson.decodeFromJsonElement<VolumeState>(payload)
                mutable.update { it.copy(live = it.live + (key to value)) }
            }
            "icon.get" -> {
                val expected = iconRequests.remove(message.id) ?: return
                val hash = payload["hash"]?.jsonPrimitive?.contentOrNull ?: return
                val png = payload["png"]?.jsonPrimitive?.contentOrNull ?: return
                if (hash == expected) {
                    val icon = withContext(Dispatchers.IO) { KeyIcon.decode(hash, png) }
                    if (transport?.socket === socket && icon != null) rememberIcon(icon)
                }
            }
            "result" -> {
                iconRequests.remove(message.id)
                val error = payload["errorCode"]?.jsonPrimitive?.contentOrNull
                if (error == "AUTH_FAILED" && welcomeRevision != null) {
                    connectionLost(errorMessage(error), retry = true, silent = true)
                    return
                }
                if (error in setOf("AUTH_FAILED", "PAIR_DENIED", "VERSION_UNSUPPORTED")) {
                    connectionLost(errorMessage(error), retry = false)
                    return
                }
                if (error == "CONNECTION_CLOSED") return
                pendingInputs.remove(message.id)?.let { keyId ->
                    flash(keyId, payload["ok"]?.jsonPrimitive?.booleanOrNull == true)
                    if (error == "ACTION_FAILED" && mutable.value.layout?.keys?.any {
                            it.id == keyId && it.actions["tap"]?.type == "routine"
                        } == true) notice("Some apps could not open. Check this routine on your PC.")
                }
                if (message.id == currentEdit) {
                    currentEdit = null
                    mutable.update {
                        it.copy(editingInFlight = false, notice = when (error) {
                            null -> null
                            "REVISION_CONFLICT" -> "The Windows deck changed. Review the new layout and try again."
                            "SAVE_FAILED" -> "Windows could not save the change."
                            else -> "Windows could not apply this edit. Check the button settings."
                        })
                    }
                    send(Envelope(type = "layout.get"))
                } else if (error == "POINTER_FAILED") notice("Windows could not send this mouse action.")
                else if (error == "APP_NOT_ACTIVE") notice("Bring the target app to the front on your PC first.")
                else if (error == "REVISION_CONFLICT") send(Envelope(type = "layout.get"))
                if (error == "UNKNOWN_KEY" || error == "UNKNOWN_PAGE")
                    send(Envelope(type = "layout.get"))
            }
        }
    }

    private fun becomeReady() {
        val revision = welcomeRevision ?: return
        val snapshot = receivedRevision ?: return
        authenticationDeadline?.cancel()
        if (snapshot < revision) return
        if (stableReset?.isActive != true) stableReset = viewModelScope.launch {
            delay(30_000)
            retryIndex = 0
        }
        if (mutable.value.connection != Connection.Ready)
            mutable.update { it.copy(connection = Connection.Ready, notice = null) }
        pendingClipboard?.let { text ->
            pendingClipboard = null
            sendClipboard(text)
        }
        if (mutable.value.connection == Connection.Ready) return
        mutable.value.layout?.let(::fetchIcons)
    }

    private fun connectionLost(message: String, retry: Boolean = true, silent: Boolean = false) {
        val wasPairing = pairing != null
        pairing = null
        if (silent && retry && active != null) {
            silentReconnect = true
            disconnect(preserveReady = true)
        } else disconnect()
        if (!silent) notice(message)
        if (!retry || wasPairing || active == null) return
        val waits = longArrayOf(2_000, 4_000, 8_000, 15_000, 30_000)
        addressIndex = 0
        val wait = waits[retryIndex.coerceAtMost(waits.lastIndex)]
        retryIndex = (retryIndex + 1).coerceAtMost(waits.lastIndex)
        reconnect?.cancel()
        reconnect = viewModelScope.launch {
            delay(wait)
            connect(silent = silentReconnect)
        }
    }

    private fun fetchIcons(layout: Layout) {
        if (mutable.value.connection != Connection.Ready) return
        val hashes = layout.keys.mapNotNull { key -> key.icon?.removePrefix("png:")?.takeIf { it.matches(Regex("[0-9a-f]{64}")) } }
            .distinct()
        iconFetch?.cancel()
        iconFetch = viewModelScope.launch {
            val directory = java.io.File(getApplication<Application>().filesDir, "pc-deck-icons")
            for (hash in hashes) {
                if (hash in mutable.value.icons || hash in iconRequests.values) continue
                val cached = withContext(Dispatchers.IO) {
                    runCatching { java.io.File(directory, "$hash.png").takeIf { it.length() in 1..32768 }?.readBytes() }.getOrNull()
                }
                if (cached != null) {
                    mutable.update { it.copy(icons = it.icons + (hash to cached)) }
                    continue
                }
                val request = Envelope(type = "icon.get", payload = buildJsonObject { put("hash", hash) })
                if (send(request)) iconRequests[request.id] = hash
                delay(40)
            }
        }
    }

    private fun rememberIcon(icon: KeyIcon) {
        mutable.update { it.copy(icons = it.icons + (icon.hash to icon.png)) }
        viewModelScope.launch(Dispatchers.IO) {
            runCatching {
                val directory = java.io.File(getApplication<Application>().filesDir, "pc-deck-icons")
                directory.mkdirs()
                if ((directory.list()?.size ?: 0) < 256)
                    java.io.File(directory, "${icon.hash}.png").writeBytes(icon.png)
            }
        }
    }

    private fun flash(key: String, ok: Boolean) {
        mutable.update { it.copy(feedback = it.feedback + (key to ok)) }
        feedbackJobs.remove(key)?.cancel()
        feedbackJobs[key] = viewModelScope.launch {
            delay(650)
            mutable.update { it.copy(feedback = it.feedback - key) }
            feedbackJobs.remove(key)
        }
    }

    private suspend fun persistPcs(activeId: String?, removed: String? = null) {
        if (runCatching { storage.savePcs(mutable.value.pcs, activeId, removed) }.isFailure)
            notice("Could not save the paired PC list.")
    }

    private fun send(request: Envelope) = transport?.socket?.send(deckJson.encodeToString(request)) == true

    override fun onCleared() {
        transport?.close()
        QuickDeckBridge.stopService(getApplication())
    }

    private fun createDownload(name: String, transfer: String): OutputStream? {
        val app = getApplication<Application>()
        val safe = name.replace(Regex("[\\\\/:*?\"<>|]"), "_")
        return try {
            if (Build.VERSION.SDK_INT >= 29) {
                val values = android.content.ContentValues().apply {
                    put(MediaStore.Downloads.DISPLAY_NAME, safe)
                    put(MediaStore.Downloads.RELATIVE_PATH, "Download/QuickDeck")
                    put(MediaStore.Downloads.IS_PENDING, 1)
                }
                val uri = app.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
                    ?: return null
                val output = app.contentResolver.openOutputStream(uri) ?: return null
                incomingPendingUris[transfer] = uri
                output
            } else {
                val directory = File(
                    Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "QuickDeck")
                directory.mkdirs()
                File(directory, safe).outputStream()
            }
        } catch (_: Exception) { null }
    }

    companion object {
        var lastAppliedClipboard: String? = null
        var lastSyncedClipboard: String? = null
    }
}

private fun errorMessage(error: String?): String = when (error) {
    "AUTH_FAILED" -> "This device is no longer authorized. Pair it again on the Windows PC."
    "PAIR_DENIED" -> "Pairing was denied or the code expired. Open a fresh code on the PC."
    "VERSION_UNSUPPORTED" -> "The app and receiver use different protocol versions."
    "REVISION_CONFLICT" -> "The deck changed on another device. Review the latest layout before retrying."
    "LAUNCH_DENIED" -> "The PC declined the launch shortcut."
    "APPROVAL_BUSY" -> "Finish the open approval on the PC and try again."
    "GRID_OCCUPIED" -> "Move or remove shortcuts outside the smaller grid first."
    "INVALID_ICON" -> "The receiver could not store this image. Try a different icon."
    "LAYOUT_LIMIT" -> "The layout is full. Remove unused profiles, pages or shortcuts."
    "FOLDER_OCCUPIED" -> "Empty the page and remove its child folders first."
    "DUPLICATE_PROCESS" -> "Another profile already follows that Windows process."
    "INVALID_LAYOUT" -> "Check the shortcut settings. A launch path must point to an existing local .exe file."
    else -> "The PC could not save the change."
}

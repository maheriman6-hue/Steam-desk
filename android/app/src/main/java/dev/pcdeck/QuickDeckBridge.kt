package dev.pcdeck

import android.content.Context
import android.content.Intent
import dev.pcdeck.data.DeckViewModel

object QuickDeckBridge {
    private var model: DeckViewModel? = null
    fun attach(viewModel: DeckViewModel) { model = viewModel }
    fun sendClipboard(text: String): Boolean = model?.sendClipboard(text) == true
    fun hasPendingClipboard(): Boolean = model?.hasPendingClipboard() == true
    fun disconnectPc() { model?.disconnectPc() }
    fun startService(context: Context) {
        val intent = Intent(context, QuickDeckService::class.java)
        if (android.os.Build.VERSION.SDK_INT >= 26)
            context.startForegroundService(intent) else context.startService(intent)
    }
    fun stopService(context: Context) {
        context.stopService(Intent(context, QuickDeckService::class.java))
    }
}

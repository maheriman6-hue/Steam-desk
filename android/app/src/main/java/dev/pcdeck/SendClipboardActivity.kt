package dev.pcdeck

import android.app.Activity
import android.content.ClipboardManager
import android.os.Bundle
import android.widget.Toast
import dev.pcdeck.data.DeckViewModel

class SendClipboardActivity : Activity() {
    private var handled = false
    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        setTheme(android.R.style.Theme_Translucent_NoTitleBar)
    }
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (!hasFocus || handled) return
        handled = true
        val text = getSystemService(ClipboardManager::class.java)
            .primaryClip?.getItemAt(0)?.text?.toString().orEmpty()
        val auto = intent.getBooleanExtra("auto", false)
        val sensitive = getSystemService(ClipboardManager::class.java)
            .primaryClipDescription?.extras?.getBoolean("android.content.extra.IS_SENSITIVE") == true
        if (auto && (text == DeckViewModel.lastSyncedClipboard || sensitive)) {
            finish()
            return
        }
        val sent = text.isNotEmpty() && QuickDeckBridge.sendClipboard(text)
        val pending = text.isNotEmpty() && !sent && QuickDeckBridge.hasPendingClipboard()
        if (!auto) Toast.makeText(this,
            if (sent) "Sent to PC" else if (pending) "Will send when connected" else "Not connected",
            Toast.LENGTH_SHORT).show()
        finish()
    }
}

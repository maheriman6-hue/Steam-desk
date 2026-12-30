package dev.pcdeck

import android.app.Activity
import android.content.ClipboardManager
import android.os.Bundle
import android.widget.Toast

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
        val sent = text.isNotEmpty() && QuickDeckBridge.sendClipboard(text)
        val pending = text.isNotEmpty() && !sent && QuickDeckBridge.hasPendingClipboard()
        Toast.makeText(this,
            if (sent) "Sent to PC" else if (pending) "Will send when connected" else "Not connected",
            Toast.LENGTH_SHORT).show()
        finish()
    }
}

package dev.pcdeck

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import android.content.ClipboardManager
import android.content.ClipData

class ProcessTextActivity : Activity() {
    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        val text = intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT)?.toString().orEmpty()
        if (text.isNotEmpty())
            getSystemService(ClipboardManager::class.java)
                .setPrimaryClip(ClipData.newPlainText("QuickDeck", text))
        val sent = text.isNotEmpty() && QuickDeckBridge.sendClipboard(text)
        val pending = text.isNotEmpty() && !sent && QuickDeckBridge.hasPendingClipboard()
        Toast.makeText(this,
            if (sent) "Sent to PC" else if (pending) "Will send when connected" else "Not connected",
            Toast.LENGTH_SHORT).show()
        finish()
    }
}

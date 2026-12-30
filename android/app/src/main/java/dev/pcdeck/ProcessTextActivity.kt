package dev.pcdeck

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.widget.Toast

class ProcessTextActivity : Activity() {
    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        val text = intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT)?.toString().orEmpty()
        val sent = text.isNotEmpty() && QuickDeckBridge.sendClipboard(text)
        Toast.makeText(this, if (sent) "Sent to PC" else "Not connected", Toast.LENGTH_SHORT).show()
        finish()
    }
}

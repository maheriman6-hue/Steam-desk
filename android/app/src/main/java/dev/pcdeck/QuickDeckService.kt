package dev.pcdeck

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.content.ClipboardManager
import android.content.ClipData
import dev.pcdeck.data.DeckViewModel
import androidx.core.app.NotificationCompat
import java.io.BufferedReader
import java.io.InputStreamReader
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class QuickDeckService : Service() {
    private lateinit var clipboard: ClipboardManager
    private val clipboardListener = ClipboardManager.OnPrimaryClipChangedListener {
        val text = clipboard.primaryClip?.getItemAt(0)?.text?.toString()
        if (text != null && text != DeckViewModel.lastAppliedClipboard)
            QuickDeckBridge.sendClipboard(text)
        DeckViewModel.lastAppliedClipboard = null
    }
    private var readerProcess: Process? = null
    private var readerThread: Thread? = null
    @Volatile var logReaderRunning = false
        private set
    override fun onBind(intent: Intent?): IBinder? = null
    override fun onCreate() {
        super.onCreate()
        clipboard = getSystemService(ClipboardManager::class.java)
        clipboard.addPrimaryClipChangedListener(clipboardListener)
    }
    override fun onDestroy() {
        clipboard.removePrimaryClipChangedListener(clipboardListener)
        stopLogReader()
        super.onDestroy()
    }
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_START_LOG_READER) {
            startLogReader()
            return START_NOT_STICKY
        }
        if (intent?.action == ACTION_STOP_LOG_READER) {
            stopLogReader()
            return START_NOT_STICKY
        }
        if (intent?.action == ACTION_DISCONNECT) {
            QuickDeckBridge.disconnectPc()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        val manager = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) {
            manager.createNotificationChannel(NotificationChannel(
                CHANNEL, "QuickDeck", NotificationManager.IMPORTANCE_LOW))
        }
        val disconnect = PendingIntent.getService(this, 1,
            Intent(this, QuickDeckService::class.java).setAction(ACTION_DISCONNECT),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val send = PendingIntent.getActivity(this, 2,
            Intent(this, SendClipboardActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val notification = NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_deck)
            .setContentTitle("QuickDeck")
            .setContentText("Running in the background")
            .setOngoing(true)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .addAction(0, "Send clipboard", send)
            .addAction(0, "Disconnect", disconnect)
            .build()
        if (Build.VERSION.SDK_INT >= 34)
            startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        else startForeground(1, notification)
        return START_STICKY
    }

    private fun startLogReader() {
        if (logReaderRunning) return
        logReaderRunning = true
        QuickDeckBridge.logReaderRunning = true
        readerThread = Thread {
            try {
                val time = SimpleDateFormat("yyyy-MM-dd HH:mm:ss.SSS", Locale.US).format(Date())
                val process = ProcessBuilder("logcat", "-T", time, "ClipboardService:E", "*:S")
                    .redirectErrorStream(true).start()
                readerProcess = process
                BufferedReader(InputStreamReader(process.inputStream)).use { reader ->
                    while (!Thread.currentThread().isInterrupted) {
                        val line = reader.readLine() ?: break
                        if (line.contains("dev.pcdeck", ignoreCase = true)) {
                            val intent = Intent(this, SendClipboardActivity::class.java)
                                .putExtra("auto", true)
                                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                            startActivity(intent)
                        }
                    }
                }
            } catch (_: Exception) {
                logReaderRunning = false
                QuickDeckBridge.logReaderRunning = false
            } finally {
                readerProcess?.destroy()
                readerProcess = null
                logReaderRunning = false
                QuickDeckBridge.logReaderRunning = false
            }
        }.also { it.start() }
    }

    private fun stopLogReader() {
        readerThread?.interrupt()
        readerProcess?.destroy()
        readerProcess = null
        readerThread = null
        logReaderRunning = false
        QuickDeckBridge.logReaderRunning = false
    }
    companion object {
        const val CHANNEL = "quickdeck"
        const val ACTION_DISCONNECT = "dev.pcdeck.DISCONNECT"
        const val ACTION_START_LOG_READER = "dev.pcdeck.START_LOG_READER"
        const val ACTION_STOP_LOG_READER = "dev.pcdeck.STOP_LOG_READER"
    }
}

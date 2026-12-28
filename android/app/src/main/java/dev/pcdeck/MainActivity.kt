package dev.pcdeck

import android.os.Bundle
import android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.graphics.Color
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.pcdeck.data.DeckViewModel
import dev.pcdeck.ui.DeckApp

class MainActivity : ComponentActivity() {
    private val model: DeckViewModel by viewModels()

    override fun onStop() {
        model.releasePointer()
        model.stopDisplay()
        super.onStop()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val state by model.state.collectAsStateWithLifecycle()
            SideEffect {
                if (state.settings.keepAwake) window.addFlags(FLAG_KEEP_SCREEN_ON)
                else window.clearFlags(FLAG_KEEP_SCREEN_ON)
                val brightness = state.settings.brightness ?: -1f
                if (window.attributes.screenBrightness != brightness)
                    window.attributes = window.attributes.apply { screenBrightness = brightness }
            }
            MaterialTheme(colorScheme = deckColors) { DeckApp(state, model) }
        }
    }
}

private val deckColors = darkColorScheme(
    primary = Color(0xFFC9F36B), onPrimary = Color(0xFF202D0A),
    primaryContainer = Color(0xFF384929), onPrimaryContainer = Color(0xFFDAF9A0),
    secondary = Color(0xFFC9F36B), onSecondary = Color(0xFF202D0A),
    secondaryContainer = Color(0xFF39482D), onSecondaryContainer = Color(0xFFC9F36B),
    background = Color(0xFF242529), onBackground = Color(0xFFF5F6F8),
    surface = Color(0xFF1D1E21), onSurface = Color(0xFFF5F6F8),
    surfaceContainer = Color(0xFF1D1E21), surfaceContainerHigh = Color(0xFF303136),
    surfaceVariant = Color(0xFF34363B), onSurfaceVariant = Color(0xFFB7BBC4),
    outline = Color(0xFF767A83), outlineVariant = Color(0xFF484A50), error = Color(0xFFFFA59D),
)

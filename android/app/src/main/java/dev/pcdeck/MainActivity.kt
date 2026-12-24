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
    secondary = Color(0xFFBDD3A2), background = Color(0xFF101410),
    surface = Color(0xFF171D17), onSurface = Color(0xFFE5EDE1),
    surfaceVariant = Color(0xFF242D24), onSurfaceVariant = Color(0xFFBFCBB9),
    outline = Color(0xFF75816F), error = Color(0xFFFFB4AA),
)

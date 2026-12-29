package dev.pcdeck

import android.os.Bundle
import android.text.Editable
import android.text.TextWatcher
import android.view.ViewGroup
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.content.ClipboardManager
import android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.graphics.Color
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.pcdeck.data.DeckViewModel
import dev.pcdeck.ui.DeckApp

class MainActivity : ComponentActivity() {
    private val model: DeckViewModel by viewModels()
    private lateinit var hiddenInput: EditText
    private var suppressInput = false
    private var previousInput = ""
    private lateinit var clipboard: ClipboardManager
    private val clipboardListener = ClipboardManager.OnPrimaryClipChangedListener {
        val text = clipboard.primaryClip?.getItemAt(0)?.text?.toString()
        if (text != null && text != DeckViewModel.lastAppliedClipboard)
            model.sendClipboard(text)
        DeckViewModel.lastAppliedClipboard = null
    }

    override fun onStop() {
        model.releasePointer()
        clipboard.removePrimaryClipChangedListener(clipboardListener)
        super.onStop()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        clipboard = getSystemService(ClipboardManager::class.java)
        clipboard.addPrimaryClipChangedListener(clipboardListener)
        hiddenInput = EditText(this).apply {
            inputType = android.text.InputType.TYPE_CLASS_TEXT or
                android.text.InputType.TYPE_TEXT_FLAG_MULTI_LINE
            imeOptions = android.view.inputmethod.EditorInfo.IME_ACTION_SEND
            layoutParams = ViewGroup.LayoutParams(1, 1)
            alpha = 0f
            isFocusable = true
            isFocusableInTouchMode = true
            setTextColor(android.graphics.Color.TRANSPARENT)
            setHintTextColor(android.graphics.Color.TRANSPARENT)
        }
        (window.decorView as ViewGroup).addView(hiddenInput)
        hiddenInput.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                if (suppressInput) return
                val current = s?.toString().orEmpty()
                if (current.length < previousInput.length)
                    repeat(previousInput.length - current.length) {
                        model.sendKeyboardKeys(listOf("BACKSPACE"))
                    }
                else if (current.length > previousInput.length)
                    model.sendKeyboardText(current.substring(previousInput.length))
                previousInput = current
                if (current.isNotEmpty()) {
                    suppressInput = true
                    hiddenInput.setText("")
                    previousInput = ""
                    suppressInput = false
                }
            }
        })
        setContent {
            val state by model.state.collectAsStateWithLifecycle()
            LaunchedEffect(state.textInputActive) {
                val imm = getSystemService(InputMethodManager::class.java)
                if (state.textInputActive) {
                    hiddenInput.requestFocus()
                    imm.showSoftInput(hiddenInput, InputMethodManager.SHOW_IMPLICIT)
                } else {
                    hiddenInput.clearFocus()
                    imm.hideSoftInputFromWindow(hiddenInput.windowToken, InputMethodManager.HIDE_IMPLICIT_ONLY)
                }
            }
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

package dev.pcdeck.ui

import android.content.Context
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager

internal enum class TrackpadPulse { Click, SecondaryClick, Scroll, Grab, Orbit, Pan, Release }

internal class DeckHaptics(context: Context) {
    private var lastTexture = 0L
    @Suppress("DEPRECATION")
    private val vibrator: Vibrator? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        context.getSystemService(VibratorManager::class.java)?.defaultVibrator
    } else {
        context.getSystemService(Context.VIBRATOR_SERVICE) as? Vibrator
    }

    val available: Boolean get() = vibrator?.hasVibrator() == true

    fun click(test: Boolean = false) {
        val motor = vibrator ?: return
        if (!motor.hasVibrator()) return
        motor.vibrate(VibrationEffect.createOneShot(if (test) 75 else 24, VibrationEffect.DEFAULT_AMPLITUDE))
    }

    fun trackpad(pulse: TrackpadPulse) {
        val motor = vibrator?.takeIf { it.hasVibrator() } ?: return
        val texture = pulse == TrackpadPulse.Scroll || pulse == TrackpadPulse.Orbit || pulse == TrackpadPulse.Pan
        if (texture) {
            val now = android.os.SystemClock.uptimeMillis()
            if (now - lastTexture < 65) return
            lastTexture = now
        }
        val effect = if (motor.hasAmplitudeControl()) {
            when (pulse) {
                TrackpadPulse.Click -> single(19, 155)
                TrackpadPulse.SecondaryClick -> pair(11, 103, 12, 14, 173)
                TrackpadPulse.Scroll -> single(9, 70)
                TrackpadPulse.Grab -> pair(11, 145, 10, 17, 186)
                TrackpadPulse.Orbit -> pair(7, 72, 11, 9, 119)
                TrackpadPulse.Pan -> single(16, 94)
                TrackpadPulse.Release -> pair(10, 111, 10, 7, 59)
            }
        } else {
            val duration = when (pulse) {
                TrackpadPulse.Scroll, TrackpadPulse.Orbit -> 10L
                TrackpadPulse.Pan, TrackpadPulse.Release -> 16L
                TrackpadPulse.Click -> 22L
                TrackpadPulse.SecondaryClick, TrackpadPulse.Grab -> 32L
            }
            VibrationEffect.createOneShot(duration, VibrationEffect.DEFAULT_AMPLITUDE)
        }
        motor.vibrate(effect)
    }

    private fun single(duration: Long, strength: Int) = VibrationEffect.createOneShot(duration, strength)

    private fun pair(first: Long, firstStrength: Int, gap: Long, second: Long, secondStrength: Int) =
        VibrationEffect.createWaveform(longArrayOf(first, gap, second), intArrayOf(firstStrength, 0, secondStrength), -1)
}

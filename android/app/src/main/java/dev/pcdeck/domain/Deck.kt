package dev.pcdeck.domain

import kotlinx.serialization.Serializable

@Serializable
data class Grid(val cols: Int = 5, val rows: Int = 3) {
    override fun toString() = "${cols} × ${rows}"
}

@Serializable
data class DeckAction(
    val type: String,
    val keys: List<String>? = null,
    val text: String? = null,
    val path: String? = null,
    val arguments: List<String>? = null,
    val url: String? = null,
    val command: String? = null,
    val target: String? = null,
    val level: Int? = null,
    val step: Int? = null,
    val steps: List<ActionStep>? = null,
    val choices: List<DeckAction>? = null,
)

@Serializable
data class ActionStep(val action: DeckAction, val delayMs: Int)

@Serializable
data class VolumeState(val value: Float = 0f, val muted: Boolean = false)

@Serializable
data class DialState(
    val dialId: String = "audio",
    val label: String = "Output",
    val mic: Boolean = false,
    val value: Float? = null,
    val muted: Boolean? = null,
    val available: Boolean = false,
)

@Serializable
data class AppMenu(val process: String, val lines: List<String>)

@Serializable
data class DeckKey(
    val id: String,
    val slot: Int,
    val title: String,
    val icon: String? = null,
    val actions: Map<String, DeckAction>,
    val menu: AppMenu? = null,
)

@Serializable
data class Page(val id: String, val keys: List<DeckKey>, val name: String? = null, val parentId: String? = null)

@Serializable
data class Profile(
    val id: String,
    val name: String,
    val grid: Grid,
    val pages: List<Page>,
    val matchProcess: String? = null,
)

@Serializable
data class Layout(
    val revision: Long,
    val profiles: List<Profile>,
    val activeProfileId: String? = null,
    val activePageId: String? = null,
) {
    val profile get() = profiles.firstOrNull { it.id == activeProfileId } ?: profiles.firstOrNull()
    val page get() = profile?.pages?.firstOrNull { it.id == activePageId } ?: profile?.pages?.firstOrNull()
    val grid get() = profile?.grid ?: Grid()
    val keys get() = page?.keys.orEmpty()
}

@Serializable
data class PhoneEdit(
    val revision: Long,
    val profileId: String,
    val pageId: String,
    val operation: String,
    val slot: Int,
    val destination: Int? = null,
    val keyId: String? = null,
    val title: String? = null,
    val sourceId: String? = null,
    val action: DeckAction? = null,
)

@Serializable
data class PairDetails(
    val host: String,
    val port: Int = 47800,
    val fingerprint: String,
    val code: String,
    val name: String = "Windows PC",
    val usb: Boolean = false,
    val fallbackHosts: List<String> = emptyList(),
) {
    fun validate() = host.isNotBlank() && host.length <= 253 && port in 1..65535 &&
        fingerprint.matches(Regex("[0-9a-fA-F]{64}")) && code.matches(Regex("[0-9]{8}"))
}

@Serializable
data class SavedPc(
    val deviceId: String,
    val host: String,
    val port: Int,
    val fingerprint: String,
    val name: String,
    val sealedToken: String,
    val usb: Boolean = false,
    val fallbackHosts: List<String> = emptyList(),
)

@Serializable
data class Preferences(
    val haptics: Boolean = true,
    val keepAwake: Boolean = true,
    val brightness: Float? = null,
    val cursorSpeed: Float = 1f,
    val scrollSpeed: Float = 1f,
    val acceleration: Float = 0f,
    val smoothing: Float = 1f,
    val tapTime: Float = 1f,
    val backgroundCopy: Boolean = false,
)

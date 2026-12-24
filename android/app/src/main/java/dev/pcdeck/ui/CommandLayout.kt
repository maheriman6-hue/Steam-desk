package dev.pcdeck.ui

internal data class AppCommand(val index: Int, val label: String, val chord: String) {
    val shortLabel get() = when (label) {
        "Developer tools" -> "Dev tools"
        "Previous tab" -> "Prev tab"
        "Reopen tab" -> "Reopen"
        "Address bar" -> "Address"
        "Private window" -> "Private"
        "Command palette" -> "Commands"
        "Rename symbol" -> "Rename"
        "New workbook" -> "New book"
        "New document" -> "New doc"
        else -> label
    }
}

internal data class CommandSection(val name: String, val items: List<AppCommand>)
internal data class CommandLayout(
    val portrait: List<CommandSection>,
    val landscape: List<List<AppCommand?>>
)

// The receiver addresses each command by its original line number, even after reordering.
internal fun arrangeCommands(lines: List<String>): CommandLayout {
    val items = lines.mapIndexed { i, line ->
        AppCommand(i, line.substringBefore('=').trim(), line.substringAfter('=', "").trim())
    }
    val remaining = items.toMutableList()
    val sections = mutableListOf<CommandSection>()
    fun group(name: String, vararg labels: String) {
        val matches = labels.mapNotNull { label ->
            remaining.firstOrNull { it.label.equals(label, true) }?.also { remaining.remove(it) }
        }
        if (matches.isNotEmpty()) sections.add(CommandSection(name, matches))
    }
    val privacy = items.firstOrNull { it.label in listOf("Incognito", "InPrivate", "Private window") }
    if (privacy != null && items.size == 20) {
        group("Tools", "History", "Downloads", "Print", "Developer tools")
        group("Window", "New window", privacy.label, "Full screen", "Bookmark")
        group("Page", "Address bar", "Find", "Refresh", "Hard refresh")
        group("Tabs", "New tab", "Reopen tab", "Last tab", "Close tab")
        group("Move", "Back", "Forward", "Previous tab", "Next tab")
        if (remaining.isEmpty()) {
            val ordered = sections.flatMap { it.items }
            val positions = listOf(13,14,0,4,5, 12,15,1,6,7, 18,19,2,8,9, 16,17,3,10,11)
            return CommandLayout(sections, positions.map { ordered[it] }.chunked(5))
        }
        sections.clear()
        remaining.clear()
        remaining.addAll(items)
    }
    when {
        items.any { it.label == "Command palette" } -> {
            group("Debug", "Run debug", "Stop debug", "Breakpoint", "Problems")
            group("View", "Command palette", "Sidebar", "Explorer", "Extensions")
            group("Navigate", "Search files", "Go to line", "Definition", "Quick open")
            group("Edit", "Find", "Replace", "Rename symbol", "Format file")
            group("Files", "New file", "Open file", "Save", "Close editor")
        }
        items.any { it.label == "New workbook" } -> {
            group("Workbook", "New workbook", "Save", "New sheet", "Create table")
            group("Cells", "Edit cell", "Format cells", "Filter", "Fill down")
        }
        items.any { it.label == "New document" } -> {
            group("Document", "New document", "Save", "Page break", "Spelling")
            group("Format", "Bold", "Italic", "Underline", "Center")
        }
    }
    // Avoid sparse rows when a custom menu happens to share a few preset labels.
    if (remaining.isNotEmpty()) {
        sections.clear()
        sections.add(CommandSection("Shortcuts", items))
    }
    val rows = (items.size + 4) / 5
    val left = items.take(rows * 2)
    val right = items.drop(rows * 2).take(rows * 2)
    val middle = items.drop(rows * 4)
    return CommandLayout(sections, List(rows) { row ->
        listOf(left.getOrNull(2 * row), left.getOrNull(2 * row + 1), middle.getOrNull(row),
            right.getOrNull(2 * row), right.getOrNull(2 * row + 1))
    })
}

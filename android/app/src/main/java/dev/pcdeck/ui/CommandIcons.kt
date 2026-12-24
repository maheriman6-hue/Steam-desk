package dev.pcdeck.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.unit.dp

// Monochrome line icons on a 24-unit grid, tinted by the active QuickDeck theme.
private fun commandPath(label: String): String? = when (label.lowercase()) {
    "history" -> "M3 4V10H9 M3 10A9 9 0 1 1 4 17 M12 7V12L15 14"
    "downloads", "download" -> "M12 3V16 M7 11L12 16L17 11 M3 16V21H21V16"
    "print" -> "M6 8V3H18V8 M6 17H3V8H21V17H18 M6 14H18V21H6Z M17 11H18"
    "developer tools", "format file" -> "M7 6L2 12L7 18 M17 6L22 12L17 18 M14 4L10 20"
    "new window" -> "M2 4H22V20H2Z M2 9H22 M5 6.5H6 M9 6.5H10"
    "incognito", "inprivate", "private window" -> "M3 11H21 M6 11L9 4L12 5L15 4L18 11 M10 17A3 3 0 1 1 4 17A3 3 0 1 1 10 17 M14 17A3 3 0 1 1 20 17A3 3 0 1 1 14 17 M10 17Q12 15 14 17"
    "full screen" -> "M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15"
    "bookmark" -> "M12 2L15 8.5L22 9.5L17 14.5L18 22L12 18L6 22L7 14.5L2 9.5L9 8.5Z"
    "address bar" -> "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12 M2 12H22 M12 2Q3 12 12 22Q21 12 12 2"
    "find", "search" -> "M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10 M15 15L21 21"
    "refresh" -> "M20 4V10H14 M4 20V14H10 M20 10A8 8 0 0 0 5 8 M4 14A8 8 0 0 0 19 16"
    "hard refresh" -> "M4 3V9H10 M4 9A9 9 0 1 1 4 16 M12 8L10 12H14L12 16"
    "new tab", "add" -> "M12 3V21 M3 12H21"
    "reopen tab", "undo" -> "M9 4L3 10L9 16 M3 10H14Q21 10 21 17V20"
    "last tab" -> "M3 12H16 M10 6L16 12L10 18 M21 4V20"
    "close tab", "close editor", "close" -> "M5 5L19 19 M19 5L5 19"
    "back" -> "M20 12H4 M11 5L4 12L11 19"
    "forward" -> "M4 12H20 M13 5L20 12L13 19"
    "previous tab" -> "M16 4L8 12L16 20"
    "next tab" -> "M8 4L16 12L8 20"
    "command palette" -> "M3 5H21V19H3Z M7 9L10 12L7 15 M13 15H17"
    "quick open", "open file", "open" -> "M3 18V4H10L13 7H20V10 M3 20L6 10H22L19 20Z"
    "new file", "new document", "new workbook" -> "M5 2H14L19 7V22H5Z M14 2V7H19 M12 10V18 M8 14H16"
    "save" -> "M3 3H17L21 7V21H3Z M7 3V9H16V3 M7 21V14H17V21"
    "replace" -> "M3 8H20L16 4 M21 16H4L8 20"
    "search files" -> "M14 10A5 5 0 1 1 4 10A5 5 0 1 1 14 10 M13 14L20 21 M16 4H21 M18 8H21"
    "go to line" -> "M10 5H21 M10 12H21 M10 19H21 M2 9L5 12L2 15"
    "definition" -> "M12 6Q7 3 2 5V19Q7 17 12 20Q17 17 22 19V5Q17 3 12 6V20"
    "rename symbol", "edit cell" -> "M4 16L17 3L21 7L8 20L3 21Z M14 6L18 10"
    "sidebar" -> "M2 4H22V20H2Z M9 4V20"
    "explorer", "copy" -> "M8 8H21V21H8Z M4 16H3V3H16V4"
    "extensions" -> "M3 4H10V11H3Z M14 2H21V9H14Z M3 15H10V22H3Z M14 15H21V22H14Z"
    "run debug", "play" -> "M6 3L21 12L6 21Z"
    "stop debug", "stop" -> "M5 5H19V19H5Z"
    "breakpoint" -> "M20 12A8 8 0 1 1 4 12A8 8 0 1 1 20 12 M12 10V14 M10 12H14"
    "problems" -> "M12 3L22 21H2Z M12 10V14 M12 17V17.5"
    "new sheet" -> "M4 2H19V12 M4 2V21H11 M4 8H19 M10 2V21 M14 17H22 M18 13V21"
    "format cells" -> "M3 4H21V20H3Z M3 10H21 M12 10V20"
    "filter" -> "M2 4H22L14 13V19L10 21V13Z"
    "fill down" -> "M12 3V17 M6 11L12 17L18 11 M4 21H20"
    "create table" -> "M3 4H21V20H3Z M3 9H21 M3 14H21 M9 9V20 M15 9V20"
    "bold" -> "M7 12H14A4 4 0 0 0 14 4H7V20H15A4 4 0 0 0 15 12H7"
    "italic" -> "M10 4H20 M4 20H14 M15 4L9 20"
    "underline" -> "M6 3V10A6 6 0 0 0 18 10V3 M4 21H20"
    "center" -> "M3 4H21 M7 9H17 M3 14H21 M7 19H17"
    "page break" -> "M5 8V2H19V8 M5 16V22H19V16 M2 12H6 M10 12H14 M18 12H22"
    "spelling" -> "M3 14L8 3L13 14 M5 10H11 M10 18L14 21L22 12"
    else -> null
}

@Composable
internal fun CommandIcon(item: AppCommand) {
    val path = remember(item.label) { commandPath(item.label)?.let { PathParser().parsePathString(it).toPath() } }
    val tint = MaterialTheme.colorScheme.primary
    if (path == null) {
        Text(item.chord.substringAfterLast('+').take(5), style = MaterialTheme.typography.labelLarge, color = tint)
    } else Canvas(Modifier.size(22.dp)) {
        scale(size.minDimension / 24f, pivot = Offset.Zero) {
            drawPath(path, tint, style = Stroke(1.8f, cap = StrokeCap.Round, join = StrokeJoin.Round))
        }
    }
}

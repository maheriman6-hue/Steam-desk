package dev.pcdeck.ui

import android.graphics.BitmapFactory
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.pcdeck.domain.DeckKey
import dev.pcdeck.domain.VolumeState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@Composable
internal fun DeckSymbol(name: String, modifier: Modifier, tint: Color = LocalContentColor.current) {
    Canvas(modifier) {
        val unit = size.minDimension / 24f
        fun p(x: Int, y: Int) = Offset(x * unit, y * unit)
        val stroke = Stroke(1.75f * unit, cap = StrokeCap.Round, join = StrokeJoin.Round)
        fun line(x: Int, y: Int, a: Int, b: Int) =
            drawLine(tint, p(x, y), p(a, b), stroke.width, StrokeCap.Round)
        fun frame(x: Int, y: Int, w: Int, h: Int) =
            drawRoundRect(tint, p(x,y), Size(w * unit, h * unit), CornerRadius(2.5f * unit), style = stroke)
        when (name) {
            "Deck", "brand" -> repeat(4) {
                drawRoundRect(tint, p(2 + it % 2 * 11, 2 + it / 2 * 11),
                    Size(8.5f * unit, 8.5f * unit), CornerRadius(1.6f * unit),
                    style = if (name == "brand") androidx.compose.ui.graphics.drawscope.Fill else stroke)
            }
            "Trackpad" -> { frame(2, 3, 20, 18); line(2, 15, 22, 15); line(12, 15, 12, 21) }
            "Settings" -> {
                for (i in 0..2) {
                    val x = if (i == 1) 16 else 8
                    val y = 5 + 7 * i
                    line(2, y, x - 3, y); line(x + 3, y, 22, y)
                    drawCircle(tint, 2.6f * unit, p(x, y), style = stroke)
                }
            }
            "Connect", "launch", "app" -> { frame(2, 3, 20, 14); line(12, 17, 12, 21); line(7, 21, 17, 21) }
            "volume" -> {
                line(5, 10, 5, 14); line(10, 5, 10, 19); line(15, 8, 15, 16); line(20, 10, 20, 14)
            }
            "routine", "media", "▶" -> drawPath(Path().apply {
                moveTo(5 * unit, 2 * unit); lineTo(22 * unit, 12 * unit); lineTo(5 * unit, 22 * unit); close()
            }, tint)
            "hotkey" -> {
                frame(2, 5, 20, 14)
                repeat(4) { drawCircle(tint, unit, p(6 + 4 * it, 10)) }
                line(8, 15, 16, 15)
            }
            "url" -> {
                drawCircle(tint, 10f * unit, style = stroke); line(2,12,22,12)
                drawOval(tint, p(8,2), Size(8 * unit, 20 * unit), style = stroke)
            }
            "text" -> { line(4, 4, 20, 4); line(12, 4, 12, 20); line(8, 20, 16, 20) }
            "navigate" -> { line(4, 12, 20, 12); line(13, 5, 20, 12); line(13, 19, 20, 12) }
            "obs" -> { drawCircle(tint, 10 * unit, style = stroke); drawCircle(tint, 5 * unit) }
            "add" -> { line(5,12,19,12); line(12,5,12,19) }
            else -> { frame(3,3,18,18); line(7,9,17,9); line(7,15,13,15) }
        }
    }
}

@Composable
internal fun DeckHeader(title: String, status: String, ready: Boolean, breadcrumb: String,
    edit: Boolean = false, editing: Boolean = false, editEnabled: Boolean = true,
    onEdit: () -> Unit = {}, openConnection: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(9.dp)) {
        DeckSymbol("brand", Modifier.size(26.dp), colors.primary)
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(breadcrumb, style = MaterialTheme.typography.labelMedium,
                color = colors.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Surface(onClick = openConnection, shape = CircleShape,
            color = if (ready) colors.primaryContainer else colors.surfaceVariant) {
            Row(Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                Box(Modifier.size(7.dp).background(if (ready) colors.primary else colors.onSurfaceVariant, CircleShape))
                Text(status, style = MaterialTheme.typography.labelMedium,
                    color = if (ready) colors.primary else colors.onSurfaceVariant)
            }
        }
        if (edit) androidx.compose.material3.FilledTonalButton(
            enabled = editEnabled, onClick = onEdit,
        ) { Text(if (editing) "Done" else "Edit") }
    }
}

@Composable
internal fun TileFace(key: DeckKey?, png: ByteArray?, menu: Boolean, editing: Boolean, audio: VolumeState?) {
    val colors = MaterialTheme.colorScheme
    var bitmap by remember(png) { mutableStateOf<ImageBitmap?>(null) }
    LaunchedEffect(png) {
        if (png != null) bitmap = withContext(Dispatchers.Default) {
            BitmapFactory.decodeByteArray(png, 0, png.size)?.asImageBitmap()
        }
    }
    BoxWithConstraints(Modifier.fillMaxSize().clearAndSetSemantics {}, contentAlignment = Alignment.Center) {
        val glyph = key?.icon?.takeIf { it.isNotBlank() && !it.startsWith("png:") }
        val art = Modifier.fillMaxSize().padding(4.dp)
        when {
            key == null -> DeckSymbol("add", Modifier.size(maxWidth * .38f),
                if (editing) colors.primary else colors.outline.copy(alpha = .6f))
            bitmap != null -> Image(bitmap!!, null, art, contentScale = ContentScale.Fit, filterQuality = FilterQuality.High)
            glyph != null && glyph != "▶" -> {
                val fontSize = with(LocalDensity.current) { (maxWidth * (.59f / (1 + .55f * (glyph.codePointCount(0, glyph.length) - 1)))).toSp() }
                Text(glyph, fontSize = fontSize, lineHeight = fontSize, color = colors.primary, maxLines = 1)
            }
            else -> DeckSymbol(glyph ?: key.actions["tap"]?.type.orEmpty(), art, colors.primary)
        }
        if (menu) Canvas(Modifier.align(Alignment.TopEnd).padding(4.dp).size(18.dp, 9.dp)) {
            drawRoundRect(Color(0xD91D1E21), cornerRadius = CornerRadius(size.height / 2))
            repeat(3) { drawCircle(Color.White, 1.2.dp.toPx(), Offset(size.width * (it + 1) / 4, center.y)) }
        }
        if (audio != null) Box(Modifier.align(Alignment.BottomCenter).padding(6.dp)
            .fillMaxWidth().height(4.dp).background(colors.surface, CircleShape)) {
            Box(Modifier.fillMaxHeight().fillMaxWidth(if (audio.muted) 1f else (audio.value / 100f).coerceIn(0f,1f))
                .background(if (audio.muted) colors.error else colors.primary, CircleShape))
        }
    }
}

@Composable
internal fun Panel(content: @Composable ColumnScope.() -> Unit) {
    Surface(Modifier.fillMaxWidth(), shape = RoundedCornerShape(20.dp), color = MaterialTheme.colorScheme.surface) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)
    }
}

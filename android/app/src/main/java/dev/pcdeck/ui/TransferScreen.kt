package dev.pcdeck.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import dev.pcdeck.data.DeckViewModel

@Composable
internal fun TransferScreen(model: DeckViewModel) {
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        uris.forEach(model::sendFile)
    }
    Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text("Clipboard")
        Text("PC clipboard text is copied to the phone while QuickDeck runs in the background. Phone clipboard text is sent to PC through the selection menu, notification button, or when QuickDeck regains focus.")
        Text("Files")
        OutlinedButton(
            modifier = Modifier.fillMaxWidth(),
            onClick = { picker.launch(arrayOf("*/*")) },
        ) { Text("Send files from phone") }
        OutlinedButton(
            modifier = Modifier.fillMaxWidth(),
            onClick = { model.requestPcFiles() },
        ) { Text("Request files copied on PC") }
        Text("When files are copied on Windows, QuickDeck sends them to the phone Downloads/QuickDeck folder.")
    }
}

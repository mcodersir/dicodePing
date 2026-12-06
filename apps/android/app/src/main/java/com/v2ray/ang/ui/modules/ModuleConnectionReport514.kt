package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.util.ConnectionReportShare
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

@Composable
internal fun ModuleConnectionReport514() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var preparing by remember { mutableStateOf(false) }
    var failed by remember { mutableStateOf(false) }
    Column(
        Modifier.fillMaxWidth().padding(14.dp).testTag("modules-connection-report"),
        verticalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        Text(stringResource(R.string.module_connection_report_title), style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.module_connection_report_summary), style = MaterialTheme.typography.bodyMedium)
        if (failed) Text(stringResource(R.string.toast_failure), color = MaterialTheme.colorScheme.error)
        TextButton(
            enabled = !preparing,
            modifier = Modifier.testTag("modules-share-connection-report"),
            onClick = {
                if (!preparing) {
                    preparing = true
                    failed = false
                    scope.launch {
                        try {
                            context.startActivity(ConnectionReportShare.prepare(context))
                        } catch (cancelled: CancellationException) {
                            throw cancelled
                        } catch (_: Exception) {
                            failed = true
                        } finally {
                            preparing = false
                        }
                    }
                }
            },
        ) { Text(stringResource(R.string.connection_report_share)) }
    }
}

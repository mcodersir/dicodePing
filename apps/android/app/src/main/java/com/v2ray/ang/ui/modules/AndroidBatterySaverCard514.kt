package com.v2ray.ang.ui.modules

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidModuleStatus514

@Composable
internal fun AndroidBatterySaverCard514(snapshot: AndroidModuleStatus514.Snapshot?) {
    Text(stringResource(R.string.module_battery_saver_title),
        Modifier.semantics { heading() }, style = MaterialTheme.typography.titleSmall)
    Text(stringResource(R.string.module_battery_saver_scope), style = MaterialTheme.typography.bodyMedium)
    val label = when (AndroidBatterySaverReceipt514.from(snapshot)) {
        AndroidBatterySaverReceipt514.NoLiveReceipt -> R.string.module_battery_saver_no_live
        AndroidBatterySaverReceipt514.NoSkipReported -> R.string.module_battery_saver_no_skip
        AndroidBatterySaverReceipt514.OptionalCheckSkipped -> R.string.module_battery_saver_skipped
    }
    Text(stringResource(label), Modifier.testTag("module-battery-saver-receipt"),
        style = MaterialTheme.typography.bodySmall)
}

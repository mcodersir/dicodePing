package com.v2ray.ang.util

import android.content.ClipData
import android.content.Context
import android.content.Intent
import androidx.core.content.FileProvider
import com.v2ray.ang.R
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Creates only the bounded connection report. Android's chooser lets the user pick a destination. */
internal object ConnectionReportShare {
    suspend fun prepare(context: Context): Intent = withContext(Dispatchers.IO) {
        val report = DiagnosticArchive.createConnectionReport(context)
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.cache", report)
        val send = Intent(Intent.ACTION_SEND).apply {
            type = "application/zip"
            putExtra(Intent.EXTRA_STREAM, uri)
            putExtra(Intent.EXTRA_TITLE, report.name)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            clipData = ClipData.newUri(context.contentResolver, report.name, uri)
        }
        Intent.createChooser(send, context.getString(R.string.connection_report_share))
    }
}

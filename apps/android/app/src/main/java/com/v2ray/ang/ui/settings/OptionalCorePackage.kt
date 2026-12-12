package com.v2ray.ang.ui.settings

import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.os.Build
import android.os.ParcelFileDescriptor
import android.provider.Settings
import androidx.core.content.FileProvider
import androidx.core.content.pm.PackageInfoCompat
import androidx.core.net.toUri
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext

private const val MaxOptionalApkBytes = 768L * 1024 * 1024
private const val OptionalApkMime = "application/vnd.android.package-archive"
internal suspend fun openVerifiedOptionalPackage(
    context: Context,
    manager: DownloadManager,
    transferId: Long,
    version: String,
): Boolean {
    val pm = context.packageManager
    // Do not copy the APK before the user grants Android's separate installer permission.
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !pm.canRequestPackageInstalls()) {
        context.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, "package:${context.packageName}".toUri()))
        return true
    }
    val staged = stageVerifiedOptionalPackage(context, manager, transferId, version) ?: return false
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.cache", staged)
    try {
        context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, OptionalApkMime)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
    } catch (e: RuntimeException) {
        staged.delete()
        throw e
    }
    return true
}

@Suppress("DEPRECATION")
private suspend fun stageVerifiedOptionalPackage(
    context: Context,
    manager: DownloadManager,
    transferId: Long,
    version: String,
): File? = withContext(Dispatchers.IO) {
    var staged: File? = null
    var verified = false
    try {
        val pm = context.packageManager
        val directory = File(context.cacheDir, "verified-optional-apk")
        if (!directory.exists() && !directory.mkdirs()) return@withContext null
        val file = File.createTempFile("verified-", ".apk", directory).also { staged = it }
        ParcelFileDescriptor.AutoCloseInputStream(manager.openDownloadedFile(transferId)).use { input ->
            file.outputStream().use { output ->
                val buffer = ByteArray(64 * 1024)
                var bytes = 0L
                while (true) {
                    ensureActive()
                    val count = input.read(buffer)
                    if (count < 0) break
                    bytes += count
                    if (bytes > MaxOptionalApkBytes) throw IOException("Optional APK exceeded its size limit")
                    output.write(buffer, 0, count)
                }
            }
        }
        val flag = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            PackageManager.GET_SIGNING_CERTIFICATES
        } else {
            PackageManager.GET_SIGNATURES
        }
        val app = pm.getPackageInfo(context.packageName, flag)
        val candidate = pm.getPackageArchiveInfo(file.absolutePath, flag) ?: return@withContext null
        if (!OptionalCorePackagePolicy.compatible(
                app.packageName, candidate.packageName,
                PackageInfoCompat.getLongVersionCode(app), PackageInfoCompat.getLongVersionCode(candidate),
                version, candidate.versionName, app.coreSignerDigests(), candidate.coreSignerDigests(),
            )
        ) return@withContext null
        verified = OptionalCorePackagePolicy.archiveIncludesFullCores(file, Build.SUPPORTED_ABIS)
        if (verified) file else null
    } catch (_: IOException) {
        null
    } catch (_: PackageManager.NameNotFoundException) {
        null
    } catch (e: SecurityException) {
        null
    } finally {
        if (!verified) staged?.delete()
    }
}

@Suppress("DEPRECATION")
private fun PackageInfo.coreSignerDigests(): Set<String> {
    val signers = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
        signingInfo?.apkContentsSigners.orEmpty()
    } else {
        signatures.orEmpty()
    }
    return signers.map { signature ->
        MessageDigest.getInstance("SHA-256").digest(signature.toByteArray()).joinToString("") { "%02x".format(it) }
    }.toSet()
}

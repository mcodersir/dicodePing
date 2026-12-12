package com.v2ray.ang.ui.settings

import android.content.Context
import android.content.IntentSender
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.os.Build
import android.os.Process
import androidx.core.content.pm.PackageInfoCompat
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext

/**
 * Dormant backend for repository-distributed APKs. No URLs or native launch paths.
 * The app must supply the record only from its existing APK-signed catalog and show its own
 * clear confirmation before this call, followed by Android's installer consent. The fixture
 * release generator verifies split manifest, APK signer and exact ABI contents before pinning.
 */
internal object OptionalCoreSplitInstaller {
    @Suppress("DEPRECATION")
    suspend fun submitApprovedSplit(
        context: Context,
        approvedPin: OptionalSplitPin,
        openAlreadyDownloaded: () -> InputStream,
        userApproved: () -> Boolean,
        resultSender: IntentSender,
    ): Int? = withContext(Dispatchers.IO) {
        val pm = context.packageManager
        val canInstall = Build.VERSION.SDK_INT < Build.VERSION_CODES.O || pm.canRequestPackageInstalls()
        if (!userApproved() || context.packageName != OptionalCoreSplitPolicy.APPLICATION_ID ||
            !canInstall) return@withContext null
        val signingFlag = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            PackageManager.GET_SIGNING_CERTIFICATES
        } else {
            PackageManager.GET_SIGNATURES
        }
        val app = try {
            pm.getPackageInfo(context.packageName, signingFlag)
        } catch (_: PackageManager.NameNotFoundException) {
            return@withContext null
        }
        val signers = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            app.signingInfo?.apkContentsSigners.orEmpty()
        } else {
            app.signatures.orEmpty()
        }
        val signerDigests = signers.map { signature ->
            MessageDigest.getInstance("SHA-256").digest(signature.toByteArray()).joinToString("") { "%02x".format(it) }
        }.toSet()
        val nativeDir = context.applicationInfo.nativeLibraryDir ?: return@withContext null
        val header = listOf("libdicodefox.so", "libsingbox.so", "libgojni.so", "libaether.so", "libusque.so")
            .firstNotNullOfOrNull { elfName ->
                try {
                    File(nativeDir, elfName).inputStream().use { input ->
                        ByteArray(20).also { bytes ->
                            java.io.DataInputStream(input).readFully(bytes)
                        }
                    }
                } catch (_: IOException) {
                    null
                }
            } ?: return@withContext null
        val abi = OptionalCoreSplitPolicy.baseAbi(header, Process.is64Bit()) ?: return@withContext null
        val pin = approvedPin.copy(sha256 = approvedPin.sha256.copyOf())
        if (!OptionalCoreSplitPolicy.eligible(pin, Build.VERSION.SDK_INT, app.packageName,
                PackageInfoCompat.getLongVersionCode(app), abi, signerDigests)) return@withContext null
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_INHERIT_EXISTING).apply {
            setAppPackageName(pin.applicationId)
            setSize(pin.bytes)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED)
            }
        }
        // No PackageInstaller creation until the installed base and user intent are verified.
        val installer = pm.packageInstaller
        val id = installer.createSession(params)
        var committed = false
        try {
            installer.openSession(id).use { session ->
                openAlreadyDownloaded().use { input ->
                    session.openWrite(pin.core.splitName + ".apk", 0, pin.bytes).use { output ->
                        OptionalCoreSplitPolicy.copyVerified(input, output, pin.bytes, pin.sha256) { ensureActive() }
                        session.fsync(output)
                    }
                }
                ensureActive()
                if (!userApproved()) return@withContext null
                // The caller must handle STATUS_PENDING_USER_ACTION only in its foreground UI,
                // using an app-explicit mutable result target, then re-query PackageManager on
                // STATUS_SUCCESS. A returned session ID does not mean installed.
                session.commit(resultSender)
                committed = true
            }
            id
        } catch (_: IOException) {
            null
        } catch (_: SecurityException) {
            null
        } finally {
            if (!committed) runCatching { installer.abandonSession(id) }
        }
    }
}

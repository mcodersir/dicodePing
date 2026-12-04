package com.v2ray.ang.ui.settings

import android.content.Context
import android.util.AtomicFile
import java.io.File
import java.io.IOException

/** Stores only selected synthetic coordinates, in private storage excluded from Android backup. */
internal class GpsLabStore(context: Context) {
    private val store = AtomicFile(File(context.noBackupFilesDir, "gps-lab-points-v1"))

    fun load(): GpsLabPoints = try {
        store.openRead().use {
            val bytes = ByteArray(GpsLabPoints.MaxBytes + 1)
            var read = 0
            while (read < bytes.size) {
                val n = it.read(bytes, read, bytes.size - read)
                if (n < 0) break
                if (n == 0) throw IOException("Unreadable GPS history")
                read += n
            }
            if (read > GpsLabPoints.MaxBytes) GpsLabPoints()
            else GpsLabPoints.parse(bytes.decodeToString(0, read))
        }
    } catch (_: IOException) {
        GpsLabPoints()
    } catch (_: SecurityException) {
        GpsLabPoints()
    }

    fun save(points: GpsLabPoints): Boolean {
        return try {
            val file = store.startWrite()
            try {
                file.write(points.serialize().encodeToByteArray())
                store.finishWrite(file)
                true
            } catch (error: IOException) {
                store.failWrite(file)
                throw error
            }
        } catch (_: IOException) {
            false
        } catch (_: SecurityException) {
            false
        }
    }
}

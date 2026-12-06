package com.v2ray.ang.core

import android.app.Service
import android.content.Context
import android.content.pm.ApplicationInfo
import java.nio.file.Path
import org.json.JSONObject
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.assertThrows
import org.junit.jupiter.api.io.TempDir
import org.mockito.kotlin.mock
import org.mockito.kotlin.verify
import org.mockito.kotlin.verifyNoMoreInteractions
import org.mockito.kotlin.whenever

class CoreHelperApplicationContextTest {
    @TempDir
    lateinit var emptyNativeDir: Path

    @Test
    fun foxHelperUsesAppContextNotServiceForNativeBinaryLookup() {
        val (service, application) = contexts()
        FoxProcess(service).use { helper ->
            val failure = assertThrows<IllegalStateException> { helper.execute(mock<JSONObject>()) }
            assertTrue(failure.message.orEmpty().startsWith("Fox helper is missing"))
        }

        verify(application).applicationInfo
        verify(service).applicationContext
        verifyNoMoreInteractions(service)
    }

    @Test
    fun singBoxHelperUsesAppContextNotServiceForNativeBinaryLookup() {
        val (service, application) = contexts()
        SingBoxProcess(service).use { helper ->
            val failure = assertThrows<IllegalStateException> { helper.start("{}", 0) }
            assertTrue(failure.message.orEmpty().startsWith("sing-box is missing"))
        }

        verify(application).applicationInfo
        verify(service).applicationContext
        verifyNoMoreInteractions(service)
    }

    private fun contexts(): Pair<Service, Context> {
        val service = mock<Service>()
        val application = mock<Context>()
        val metadata = mock<ApplicationInfo>().apply { nativeLibraryDir = emptyNativeDir.toString() }
        whenever(service.applicationContext).thenReturn(application)
        whenever(application.applicationInfo).thenReturn(metadata)
        return service to application
    }
}

package com.v2ray.ang.core

import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.handler.MmkvManager
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.util.UUID
import java.util.concurrent.TimeUnit

class FoxNativeTest {
    @Test fun browserSignInHandsSessionToNativeConfirmationCore() = BrowserBridgeFixture.exercise()
    @Test fun packagedTransportHelpersExecuteOnTheDevicePageSize() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        for (name in listOf("liblyrebird.so", "libpsiphon-tunnel-core.so")) {
            val executable = File(context.applicationInfo.nativeLibraryDir, name)
            assertTrue(name, executable.isFile)
            val process = ProcessBuilder(executable.absolutePath, "-version").redirectErrorStream(true).start()
            try {
                assertTrue(name, process.waitFor(15, TimeUnit.SECONDS))
                val output = process.inputStream.bufferedReader().readText()
                assertEquals(name + ": " + output, 0, process.exitValue())
                assertTrue(name, output.isNotBlank())
            } finally { if (process.isAlive) process.destroyForcibly() }
        }
    }

    @Test fun diagnosticArchiveContainsFailureDetailsWithoutCredentials() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val archive = com.v2ray.ang.util.DiagnosticArchive
        val privateFixture = "Fox raw fixture password=sentinel-secret Bearer sentinel-token account@example.invalid https://example.invalid/watch 203.0.113.57"
        archive.append(privateFixture)
        archive.recordConnection(
            com.v2ray.ang.util.ConnectionDiagnosticEvent.MANUAL_DELAY_FAILED,
            com.v2ray.ang.util.DiagnosticEntryRoute.FOX_VIA_WARP,
            durationMillis = 1234,
        )
        val file = archive.createConnectionReport(context)
        try {
            java.util.zip.ZipFile(file).use { zip ->
                assertEquals(setOf("summary.txt", "connection-events.txt", "README.txt"), zip.entries().asSequence().map { it.name }.toSet())
                val events = zip.getInputStream(zip.getEntry("connection-events.txt")).bufferedReader().use { it.readText() }
                assertTrue(events.contains("event=MANUAL_DELAY_FAILED entry=FOX_VIA_WARP duration_ms=1234"))
                val summary = zip.getInputStream(zip.getEntry("summary.txt")).bufferedReader().use { it.readText() }
                assertTrue(summary.contains("app_visible_network="))
                val all = zip.entries().asSequence().map { zip.getInputStream(it).bufferedReader().use { reader -> reader.readText() } }.joinToString("\n")
                for (raw in listOf("Fox raw fixture", "sentinel-secret", "sentinel-token", "account@example.invalid", "https://example.invalid/watch", "203.0.113.57")) {
                    assertFalse("Unexpected raw data in the shared report", all.contains(raw))
                }
            }
        } finally { file.delete() }
    }

    @Test fun independentSingBoxIsBundledAndExecutable() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val executable = File(context.applicationInfo.nativeLibraryDir, "libsingbox.so")
        assertTrue(executable.isFile)
        val process = ProcessBuilder(executable.absolutePath, "version").redirectErrorStream(true).start()
        try {
            assertTrue(process.waitFor(15, TimeUnit.SECONDS))
            val output = process.inputStream.bufferedReader().readText()
            assertEquals(output, 0, process.exitValue())
            assertTrue(output, output.contains("sing-box version 1.14.4"))
        } finally { if (process.isAlive) process.destroyForcibly() }
    }

    @Test fun independentSingBoxStartsAndStopsWithoutChangingFox() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val port = java.net.ServerSocket(0).use { it.localPort }
        val fixture = java.net.ServerSocket(0)
        val responder = kotlin.concurrent.thread {
            runCatching { while (!fixture.isClosed) fixture.accept().use { socket ->
                socket.soTimeout = 5000
                val reader = socket.getInputStream().bufferedReader()
                while (!reader.readLine().isNullOrEmpty()) { }
                socket.getOutputStream().write("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n".toByteArray())
                socket.getOutputStream().flush()
            } }
        }
        val config = SingBoxConfig.prepare("""{"outbounds":[{"type":"direct","tag":"direct"}]}""", port)
        val helper = SingBoxProcess(context)
        try {
            helper.start(config, port); assertTrue(helper.isAlive)
            assertTrue(AetherDelayTester.requestDelay(port, "http://127.0.0.1:${fixture.localPort}/generate_204") > 0)
        }
        finally { helper.close(); fixture.close(); responder.join(5000) }
        assertFalse(helper.isAlive)
    }

    @Test fun helperRunsAndLoadsAndroidTrustStoreWithoutLeakingCredentials() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val executable = File(context.applicationInfo.nativeLibraryDir, "libdicodefox.so")
        val process = ProcessBuilder(executable.absolutePath, "--version").redirectErrorStream(true).start()
        try {
            assertTrue(process.waitFor(10, TimeUnit.SECONDS)); assertEquals(0, process.exitValue())
            assertTrue(process.inputStream.bufferedReader().readText().startsWith("DicodePing Fox ${com.v2ray.ang.BuildConfig.VERSION_NAME.substringBefore('-')} "))
        } finally { if (process.isAlive) process.destroyForcibly() }
        assertTrue(FoxAccounts.roots().contains("BEGIN CERTIFICATE"))
        // Invalid input fails privately without making an authentication request.
        val error = runCatching { FoxAccounts.request(context, JSONObject().put("operation", "login").put("email", "invalid").put("password", "sentinel-never-saved")) }.exceptionOrNull()
        assertTrue("Expected a private input error, received: $error", error is FoxError)
        assertEquals("input", (error as FoxError).code)
    }
    @Test fun api28ConnectionOwnerLookupReturnsUnknownWithoutPlatformCall() {
        org.junit.Assume.assumeTrue(android.os.Build.VERSION.SDK_INT == 28)
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val owner = CoreServiceManager.XrayProcessFinder(context)
        assertEquals(-1L, owner.findProcessByConnection("tcp", "127.0.0.1", 1, "127.0.0.1", 2))
    }

    @Test fun nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        CoreNativeManager.initCoreEnv(context)
        val server = java.net.ServerSocket(0, 1, java.net.InetAddress.getByName("127.0.0.1"))
        val requests = java.util.concurrent.atomic.AtomicInteger()
        val worker = kotlin.concurrent.thread(isDaemon = true) {
            server.accept().use { client ->
                client.soTimeout = 10000
                val input = java.io.DataInputStream(client.getInputStream()); val output = client.getOutputStream()
                check(input.readUnsignedByte() == 5)
                val methods = ByteArray(input.readUnsignedByte()); input.readFully(methods)
                output.write(byteArrayOf(5, 0)); output.flush()
                check(input.readUnsignedByte() == 5); check(input.readUnsignedByte() == 1); input.readUnsignedByte()
                when (input.readUnsignedByte()) {
                    1 -> input.readFully(ByteArray(4))
                    3 -> input.readFully(ByteArray(input.readUnsignedByte()))
                    4 -> input.readFully(ByteArray(16))
                    else -> error("Invalid SOCKS address")
                }
                input.readUnsignedShort()
                output.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0)); output.flush()
                val header = StringBuilder()
                while (!header.endsWith("\r\n\r\n") && header.length < 8192) header.append(input.readUnsignedByte().toChar())
                check(header.startsWith("GET ")); requests.incrementAndGet()
                Thread.sleep(25) // Keep the measured success distinguishable from a zero/error result.
                output.write("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK".toByteArray()); output.flush()
            }
        }
        try {
            val config = SingBoxConfig.xrayBridge(server.localPort, com.v2ray.ang.util.Utils.findRandomFreePort())
            assertEquals("socks", config.getAsJsonArray("outbounds")[0].asJsonObject.get("protocol").asString)
            val delay = CoreNativeManager.measureOutboundDelay(config.toString(), "http://fox-fixture.invalid/success")
            assertTrue("Native SOCKS bridge returned $delay", delay > 0); assertEquals(1, requests.get())
        } finally { server.close(); worker.join(1500) }
    }
    /** Allowlisted, regenerated direction; never log JSON or treat this as the live daemon snapshot. */
    private fun fixtureGeneratedDirection(context: android.content.Context, guid: String, socksPort: Int, peerPort: Int): String =
        runCatching {
            val result = CoreConfigManager.getV2rayConfig(context, guid)
            if (!result.status) return@runCatching "unavailable"
            val root = com.google.gson.JsonParser.parseString(result.content).asJsonObject
            val socks = root.getAsJsonArray("inbounds").any {
                val inbound = it.asJsonObject
                inbound.get("protocol")?.asString == "socks" && inbound.get("port")?.asInt == socksPort
            }
            val peer = root.getAsJsonArray("outbounds").any {
                val outbound = it.asJsonObject
                outbound.get("protocol")?.asString == "vless" &&
                    outbound.getAsJsonObject("settings")?.getAsJsonArray("vnext")?.any { next ->
                        val server = next.asJsonObject
                        server.get("address")?.asString == "127.0.0.1" && server.get("port")?.asInt == peerPort
                    } == true
            }
            "socks_${socks}_peer_${peer}"
        }.getOrDefault("unavailable")

    /** Diagnostic only: TCP dials local SOCKS; CONNECT repeats the same owned fixture destination. */
    private fun fixtureRawSocksHttp(socksPort: Int, fixturePort: Int): String {
        val deadline = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(1500)
        var stage = "tcp"
        return runCatching {
            java.net.Socket(java.net.Proxy.NO_PROXY).use { socket ->
                socket.connect(java.net.InetSocketAddress("127.0.0.1", socksPort), 300)
                val input = socket.getInputStream()
                val output = socket.getOutputStream()
                fun next(): Int {
                    val left = deadline - System.nanoTime()
                    if (left <= 0) throw java.net.SocketTimeoutException()
                    socket.soTimeout = TimeUnit.NANOSECONDS.toMillis(left).toInt().coerceIn(1, 1500)
                    return input.read().also { if (it < 0) throw java.io.EOFException() }
                }
                stage = "greeting"
                output.write(byteArrayOf(5, 1, 0))
                if (next() != 5 || next() != 0) return@use "greeting_rejected"
                stage = "connect"
                output.write(byteArrayOf(5, 1, 0, 1, 192.toByte(), 0, 2, 10, (fixturePort shr 8).toByte(), fixturePort.toByte()))
                if (next() != 5) return@use "connect_invalid"
                val reply = next()
                if (reply != 0) return@use "connect_reply_$reply"
                if (next() != 0) return@use "connect_invalid"
                val addressLength = when (next()) {
                    1 -> 4
                    3 -> next()
                    4 -> 16
                    else -> return@use "connect_invalid"
                }
                repeat(addressLength + 2) { next() }
                stage = "http"
                output.write("GET /integration HTTP/1.1\r\nHost: 192.0.2.10:$fixturePort\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
                val response = StringBuilder()
                repeat(1024) {
                    val value = try { next() } catch (_: java.io.EOFException) { return@use "http_unexpected" }
                    response.append(value.toChar())
                    if (response.endsWith("\r\n\r\nvless-ok")) {
                        return@use if (response.startsWith("HTTP/1.1 200 ")) "http_ok" else "http_unexpected"
                    }
                }
                "http_unexpected"
            }
        }.getOrElse { failure ->
            when (failure) {
                is java.net.SocketTimeoutException -> "${stage}_timeout"
                is java.io.EOFException -> "${stage}_eof"
                else -> "${stage}_error"
            }
        }
    }

    @Test fun normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val context = instrumentation.targetContext
        MmkvManager.initialize(context)
        val auto = MmkvManager.decodeSettingsBool(com.v2ray.ang.AppConfig.PREF_DICODE_AUTO_TEST, false)
        val logLevel = MmkvManager.decodeSettingsString(com.v2ray.ang.AppConfig.PREF_LOGLEVEL)
        val lastFailure = java.util.concurrent.atomic.AtomicReference<String>("")
        val hev = MmkvManager.decodeSettingsBool(com.v2ray.ang.AppConfig.PREF_USE_HEV_TUNNEL, false)
        val routingKey = com.v2ray.ang.AppConfig.PREF_ROUTING_RULESET
        val settings = com.tencent.mmkv.MMKV.mmkvWithID("SETTING", com.tencent.mmkv.MMKV.MULTI_PROCESS_MODE)
        val hadRouting = settings.containsKey(routingKey)
        val savedRouting = settings.decodeString(routingKey)
        val selected = MmkvManager.getSelectServer()
        val guid = UUID.randomUUID().toString()
        val subscription = "integration-497-" + guid
        val user = UUID.randomUUID().toString()
        val port = com.v2ray.ang.util.Utils.findRandomFreePort()
        val tlsPort = com.v2ray.ang.util.Utils.findRandomFreePort()
        val cert = File(context.cacheDir, "native-fixture-cert.pem.txt")
        val key = File(context.cacheDir, "native-fixture-key.pem.txt")
        for (file in listOf(cert, key)) instrumentation.context.assets.open(file.name).use { input -> file.outputStream().use { input.copyTo(it) } }
        val endpoint = java.net.ServerSocket(0, 8, java.net.InetAddress.getByName("127.0.0.1"))
        val hits = java.util.concurrent.atomic.AtomicInteger()
        val http = kotlin.concurrent.thread(isDaemon = true) {
            while (!endpoint.isClosed) {
                val accepted = runCatching { endpoint.accept() }.getOrNull() ?: break
                kotlin.concurrent.thread(isDaemon = true) { runCatching { accepted.use { client ->
                    client.soTimeout = 5000
                    val input = client.getInputStream().bufferedReader()
                    while (!input.readLine().isNullOrEmpty()) { }
                    hits.incrementAndGet()
                    client.getOutputStream().write("HTTP/1.1 200 OK\r\nContent-Length: 8\r\nConnection: close\r\n\r\nvless-ok".toByteArray())
                } } }
            }
        }
        CoreNativeManager.initCoreEnv(context)
        val server = CoreNativeManager.newCoreController(object : libv2ray.CoreCallbackHandler {
            override fun startup(): Long = 0
            override fun shutdown(): Long = 0
            override fun onEmitStatus(l: Long, s: String?): Long = 0
        })
        try {
            MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_DICODE_AUTO_TEST, false)
            MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_LOGLEVEL, "debug")
            com.v2ray.ang.util.LogUtil.refreshLogLevel()
            MmkvManager.encodeServerConfig(guid, com.v2ray.ang.dto.entities.ProfileItem.create(com.v2ray.ang.enums.EConfigType.VLESS).apply {
                subscriptionId = subscription; remarks = "VLESS integration fixture"; this.server = "127.0.0.1"; serverPort = port.toString(); password = user; security = "none"; network = "tcp"
            })
            instrumentation.uiAutomation.executeShellCommand("appops set ${context.packageName} ACTIVATE_VPN allow").use {
                android.os.ParcelFileDescriptor.AutoCloseInputStream(it).bufferedReader().readText()
            }
            assertTrue("Synthetic fixture VPN consent is not available", android.net.VpnService.prepare(context) == null)
            // Only this controlled test server may redirect traffic to its loopback HTTP fixture.
            server.startLoop("""{"log":{"loglevel":"debug","access":""},"inbounds":[{"listen":"127.0.0.1","port":$port,"protocol":"vless","settings":{"clients":[{"id":"$user"}],"decryption":"none"}},{"listen":"127.0.0.1","port":$tlsPort,"protocol":"vless","settings":{"clients":[{"id":"$user"}],"decryption":"none"},"streamSettings":{"network":"ws","security":"tls","wsSettings":{"path":"/native-fixture"},"tlsSettings":{"alpn":["http/1.1"],"certificates":[{"certificateFile":"${cert.absolutePath}","keyFile":"${key.absolutePath}"}]}}}],"outbounds":[{"protocol":"freedom","tag":"direct","settings":{"redirect":"127.0.0.1:${endpoint.localPort}","finalRules":[{"action":"allow","ip":["127.0.0.1/32"]}]}}]}""", 0)
            androidx.test.core.app.ActivityScenario.launch<com.v2ray.ang.ui.main.MainActivity>(
                android.content.Intent(context, com.v2ray.ang.ui.main.MainActivity::class.java)
                    .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)).use {
                // The default private-IP policy also covers TEST-NET-1. Keep that
                // behavior, but send only this fixture's TCP destination through VLESS.
                com.v2ray.ang.handler.SettingsManager.changeRoutingRulesets {
                    val original = checkNotNull(MmkvManager.decodeRoutingRulesets())
                    assertTrue("Fixture expects the default direct-private rule", original.any {
                        it.enabled && it.outboundTag == com.v2ray.ang.AppConfig.TAG_DIRECT &&
                            it.ip?.contains(com.v2ray.ang.AppConfig.GEOIP_PRIVATE) == true
                    })
                    val fixtureRule = com.v2ray.ang.dto.entities.RulesetItem(
                        id = UUID.randomUUID().toString(),
                        ip = listOf("192.0.2.10/32"), port = endpoint.localPort.toString(), network = "tcp",
                        outboundTag = com.v2ray.ang.AppConfig.TAG_PROXY,
                    )
                    assertTrue("Could not save fixture-only routing rule",
                        MmkvManager.encodeRoutingRulesets((listOf(fixtureRule) + original).toMutableList()))
                }
                // Exercise both the reference native TUN and the optional HEV reader.
                for ((useHev, useTls) in listOf(false to false, false to true, true to false, true to true)) {
                    MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_USE_HEV_TUNNEL, useHev)
                    // Older/manual/imported profiles can omit VLESS encryption or store an empty value.
                    val legacy = MmkvManager.decodeServerConfig(guid)!!
                    legacy.method = if (useHev) "  " else null
                    legacy.serverPort = (if (useTls) tlsPort else port).toString()
                    legacy.network = if (useTls) "ws" else "tcp"
                    legacy.security = if (useTls) "tls" else "none"
                    legacy.path = if (useTls) "/native-fixture" else null
                    legacy.sni = if (useTls) "localhost" else null
                    legacy.alpn = if (useTls) "http/1.1" else null
                    legacy.insecure = false
                    legacy.pinnedCA256 = if (useTls) "8dd12f476cf0b30ddc7a7f71308f613c58458065afa1fc0fd71b2f4ad723fd91" else null // Trust only the local fixture certificate.
                    MmkvManager.encodeServerConfig(guid, legacy)
                    MmkvManager.setSelectServer(guid)
                    val generated = CoreConfigManager.getV2rayConfig(context, guid)
                    assertTrue("Could not generate the owned fixture route", generated.status)
                    val rules = com.google.gson.JsonParser.parseString(generated.content).asJsonObject
                        .getAsJsonObject("routing").getAsJsonArray("rules").map { it.asJsonObject }
                    val fixtureIndex = rules.indexOfFirst { rule ->
                        rule.get("outboundTag")?.asString == com.v2ray.ang.AppConfig.TAG_PROXY &&
                            rule.get("network")?.asString == "tcp" && rule.get("port")?.asString == endpoint.localPort.toString() &&
                            rule.getAsJsonArray("ip")?.map { it.asString } == listOf("192.0.2.10/32")
                    }
                    val privateIndex = rules.indexOfFirst { rule ->
                        rule.get("outboundTag")?.asString == com.v2ray.ang.AppConfig.TAG_DIRECT &&
                            rule.getAsJsonArray("ip")?.any {
                                it.asString == "ext:${com.v2ray.ang.AppConfig.GEOIP_ONLY_CN_PRIVATE_DAT}:private"
                            } == true
                    }
                    assertTrue("Fixture route must precede the unchanged direct-private rule",
                        fixtureIndex >= 0 && privateIndex > fixtureIndex)
                    LauncherManager.startService(context, guid)
                    val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(20)
                    var response = ""
                    var lastStage = "idle"
                    while (System.nanoTime() < deadline && response != "vless-ok") {
                        response = runCatching {
                            val proxy = java.net.Proxy(java.net.Proxy.Type.SOCKS, java.net.InetSocketAddress("127.0.0.1", com.v2ray.ang.handler.SettingsManager.getSocksPort()))
                            val connection = java.net.URL("http://192.0.2.10:${endpoint.localPort}/integration").openConnection(proxy)
                            connection.connectTimeout = 500; connection.readTimeout = 1000
                            if (android.os.Build.VERSION.SDK_INT == 28) {
                                lastStage = "connect"
                                connection.connect()
                                lastStage = "response"
                            }
                            connection.getInputStream().use { it.bufferedReader().readText() }
                        }.onFailure { failure ->
                            lastFailure.set(failure.javaClass.simpleName)
                        }.getOrDefault("")
                        if (response != "vless-ok") Thread.sleep(100)
                    }
                    val connectivity = context.getSystemService(android.net.ConnectivityManager::class.java)
                    val transportUp = connectivity.allNetworks.any { network ->
                        connectivity.getNetworkCapabilities(network)?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_VPN) == true
                    }
                    // Diagnostic only, after the failed owned fixture. Check the same local listener,
                    // not the external network. This does not retry or relax the traffic assertion.
                    val localSocks = response == "vless-ok" || runCatching {
                        java.net.Socket().use { socket ->
                            socket.connect(java.net.InetSocketAddress("127.0.0.1", com.v2ray.ang.handler.SettingsManager.getSocksPort()), 300)
                            socket.soTimeout = 300
                            socket.getOutputStream().write(byteArrayOf(5, 1, 0))
                            val input = socket.getInputStream()
                            input.read() == 5 && input.read() == 0
                        }
                    }.getOrDefault(false)
                    val state = "HEV=$useHev TLS=$useTls hits=${hits.get()} server=${server.isRunning} vpn=$transportUp http=${response == "vless-ok"} kind=${lastFailure.get().ifBlank { "none" }} stage=$lastStage localSocks=$localSocks"
                    android.util.Log.i("DicodeVlessProof514", state)
                    if (response != "vless-ok") {
                        val socksPort = com.v2ray.ang.handler.SettingsManager.getSocksPort()
                        val peerPort = if (useTls) tlsPort else port
                        val direction = fixtureGeneratedDirection(context, guid, socksPort, peerPort)
                        val raw = fixtureRawSocksHttp(socksPort, endpoint.localPort)
                        android.util.Log.i("DicodeVlessProof514", "fixtureRaw=$raw generated=$direction")
                    }
                    assertEquals("Controlled VPN fixture mismatch: $state", "vless-ok", response)
                    Thread.sleep(1200) // A delayed onDestroy from the old session must not stop this one.
                    assertTrue("No VPN transport", connectivity.allNetworks.any { network ->
                        connectivity.getNetworkCapabilities(network)?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_VPN) == true
                    })
                    LauncherManager.stopService(context)
                    val stopDeadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
                    while (System.nanoTime() < stopDeadline && connectivity.allNetworks.any { network ->
                        connectivity.getNetworkCapabilities(network)?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_VPN) == true
                    }) Thread.sleep(50)
                }
            }
            assertTrue(hits.get() >= 4)
        } finally {
            try {
                LauncherManager.stopService(context)
                runCatching { server.stopLoop() }
                endpoint.close(); http.join(1000)
                cert.delete(); key.delete()
                MmkvManager.removeServer(guid)
                selected?.let(MmkvManager::setSelectServer)
                MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_USE_HEV_TUNNEL, hev)
                MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_DICODE_AUTO_TEST, auto)
                MmkvManager.encodeSettings(com.v2ray.ang.AppConfig.PREF_LOGLEVEL, logLevel)
                com.v2ray.ang.util.LogUtil.refreshLogLevel()
            } finally {
                com.v2ray.ang.handler.SettingsManager.changeRoutingRulesets {
                    if (hadRouting) {
                        assertTrue("Could not restore the original routing value",
                            settings.encode(routingKey, checkNotNull(savedRouting)))
                    } else {
                        settings.removeValueForKey(routingKey)
                    }
                    assertTrue("Original routing value was not preserved",
                        settings.containsKey(routingKey) == hadRouting && settings.decodeString(routingKey) == savedRouting)
                }
            }
        }
    }

    @Test fun subscriptionRefreshAndFeedSplitKeepStoredDiagnostics() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        MmkvManager.initialize(context)
        val primary = "metrics-primary-" + UUID.randomUUID()
        val secondary = "metrics-secondary-" + UUID.randomUUID()
        val link = "vless://${UUID.randomUUID()}@example.org:443?security=tls&type=ws#first-name"
        try {
            assertEquals(1, com.v2ray.ang.handler.AngConfigManager.importBatchConfig(link, primary, false).first)
            val guid = MmkvManager.decodeServerList(primary).single()
            MmkvManager.encodeServerTestDelayMillis(guid, 123)
            MmkvManager.encodeServerLocation(guid, "DE", "203.0.113.1")
            MmkvManager.encodeServerSpeed(guid, "12 Mbps")
            assertEquals(1, com.v2ray.ang.handler.AngConfigManager.importBatchConfig(link.replace("first-name", "renamed"), primary, false).first)
            assertEquals(guid, MmkvManager.decodeServerList(primary).single())
            MmkvManager.moveSubscriptionProfiles(primary, secondary)
            assertTrue(MmkvManager.decodeServerList(primary).isEmpty())
            assertEquals(guid, MmkvManager.decodeServerList(secondary).single())
            val saved = MmkvManager.decodeServerAffiliationInfo(guid)!!
            assertEquals(123L, saved.testDelayMillis); assertEquals("DE", saved.countryCode); assertEquals("12 Mbps", saved.speedText)
        } finally {
            MmkvManager.removeServerViaSubid(primary)
            MmkvManager.removeServerViaSubid(secondary)
        }
    }

    @Test fun distinctCustomCredentialsKeepTheirOwnMetricsWhenTheFeedRefreshes() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        MmkvManager.initialize(context)
        val group = "custom-metrics-" + UUID.randomUUID()
        val raws = listOf(UUID.randomUUID(), UUID.randomUUID()).map { id ->
            """{"remarks":"Custom fixture","inbounds":[],"outbounds":[{"tag":"proxy","protocol":"vless","settings":{"vnext":[{"address":"example.org","port":443,"users":[{"id":"$id","encryption":"none"}]}]}}]}"""
        }
        val feed = raws.joinToString("\n") { "dicode-json://" + java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(it.toByteArray()) }
        try {
            assertEquals(2, com.v2ray.ang.handler.AngConfigManager.importBatchConfig(feed, group, false).first)
            val before = MmkvManager.decodeServerList(group).associateBy { MmkvManager.decodeServerRaw(it)!! }
            before.values.forEachIndexed { i, guid -> MmkvManager.encodeServerTestDelayMillis(guid, (i + 1) * 100L) }
            val delays = before.values.associateWith { MmkvManager.decodeServerAffiliationInfo(it)!!.testDelayMillis }
            assertEquals(2, com.v2ray.ang.handler.AngConfigManager.importBatchConfig(feed, group, false).first)
            val after = MmkvManager.decodeServerList(group).associateBy { MmkvManager.decodeServerRaw(it)!! }
            assertEquals(before, after)
            delays.forEach { (guid, delay) -> assertEquals(delay, MmkvManager.decodeServerAffiliationInfo(guid)!!.testDelayMillis) }
        } finally { MmkvManager.removeServerViaSubid(group) }
    }

    @Test fun delayedServiceStartCannotUndoManualDisconnect() {
        val version = LauncherManager.beginConnectionRequest()
        val command = android.content.Intent().putExtra("dicode_connection_request", version)
        assertEquals(version, LauncherManager.startRequestVersion(command))
        assertTrue(LauncherManager.isCurrentStartRequest(command))
        LauncherManager.cancelPendingConnectionRequests()
        assertFalse(LauncherManager.isCurrentStartRequest(command))
        command.putExtra("dicode_connection_request", LauncherManager.beginConnectionRequest())
        assertTrue(LauncherManager.isCurrentStartRequest(command))
    }
    @Test fun nativePingRejectsCaptivePortalInsteadOfAValid204() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        CoreNativeManager.initCoreEnv(context)
        for (status in listOf(200, 204)) {
            val listener = java.net.ServerSocket(0, 8, java.net.InetAddress.getByName("127.0.0.1"))
            listener.soTimeout = 15000
            val requests = java.util.concurrent.atomic.AtomicInteger()
            val worker = kotlin.concurrent.thread {
                repeat(2) {
                    listener.accept().use { socket ->
                        socket.soTimeout = 5000
                        val input = socket.getInputStream().bufferedReader()
                        while (!input.readLine().isNullOrEmpty()) { }
                        requests.incrementAndGet()
                        val body = if (status == 204) "" else "<html>Network login</html>"
                        socket.getOutputStream().write("HTTP/1.1 $status Test\r\nContent-Length: ${body.length}\r\nConnection: close\r\n\r\n$body".toByteArray())
                    }
                }
            }
            try {
                val delay = CoreNativeManager.measureOutboundDelay("""{"outbounds":[{"tag":"proxy","protocol":"freedom"}]}""", "http://127.0.0.1:${listener.localPort}/generate_204")
                assertEquals("HTTP $status was classified incorrectly", status == 204, delay > 0)
                assertEquals(2, requests.get())
            } finally { listener.close(); worker.join(1500) }
        }
    }
    @Test fun encryptedMultiAccountVaultAndSingleProfileSurviveUpdatesAndLocalDeletion() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val id = UUID.randomUUID().toString().replace("-", "")
        val second = UUID.randomUUID().toString().replace("-", "")
        val account = FoxAccount(id, "REC", JSONObject().put("email", "fixture@example.test").put("access_token", "private-session-sentinel"), JSONObject().put("quota_max", 50000000000L))
        try {
            FoxAccounts.save(context, account, true)
            FoxAccounts.save(context, FoxAccount(second, "US", JSONObject().put("email", "second@example.test"), JSONObject()), true)
            val ciphertext = File(context.noBackupFilesDir, "fox-accounts.enc").readBytes().toString(Charsets.UTF_8)
            assertFalse(ciphertext.contains("private-session-sentinel")); assertFalse(ciphertext.contains(account.email))
            val guid = FoxAccounts.sync(context, account)
            account.country = "DE"; FoxAccounts.save(context, account)
            assertEquals(guid, FoxAccounts.sync(context, account))
            val saved = MmkvManager.decodeServerConfig(guid)!!
            assertEquals(com.v2ray.ang.enums.EConfigType.SOCKS, saved.configType)
            assertEquals("127.0.0.1", saved.server); assertEquals("7854", saved.serverPort)
            assertEquals(id, FoxAccounts.profile(saved)!!.accountId)
            val copied = saved.copy(foxAccountId = null, foxCountry = null)
            assertEquals(id, FoxAccounts.resolveProfile(context, copied)!!.accountId)
            assertNull(FoxAccounts.resolveProfile(context, copied.copy(subscriptionId = "")))
            val runtime = CoreConfigManager.getV2rayConfig(context, guid)
            assertTrue(runtime.status); assertEquals(id, runtime.foxAccountId); assertEquals(7854, runtime.foxPort)
            assertFalse(runtime.content.contains("private-session-sentinel"))
            val group = saved.subscriptionId
            assertEquals(1, MmkvManager.decodeServerList(group).size)
            assertEquals("DE", FoxAccounts.profile(MmkvManager.decodeServerRaw(guid)!!)!!.country)
            FoxAccounts.updateSession(context, id, JSONObject().put("email", account.email).put("access_token", "new-token"))
            assertEquals("DE", FoxAccounts.get(context, id).country)
            FoxAccounts.remove(context, id); FoxAccounts.save(context, account)
            assertFalse(FoxAccounts.list(context).any { it.id == id }); assertNotNull(FoxAccounts.get(context, second))
            assertNull(MmkvManager.decodeServerConfig(guid))
        } finally { FoxAccounts.remove(context, id); FoxAccounts.remove(context, second) }
    }
}

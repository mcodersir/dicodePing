package com.v2ray.ang.ui.main

import android.app.Application
import android.graphics.Bitmap
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.SubscriptionUpdateResult
import com.v2ray.ang.dto.TestServiceMessage
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.dto.entities.ServerAffiliationInfo
import com.v2ray.ang.dto.entities.ServersCache
import com.v2ray.ang.dto.entities.SubscriptionCache
import com.v2ray.ang.dto.entities.SubscriptionItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.extension.moveItem
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import org.junit.jupiter.api.AfterEach
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.BeforeEach
import org.junit.jupiter.api.Test
import org.mockito.kotlin.mock
import java.util.Collections
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

class MainViewModelServersChangedTest {
    private lateinit var mainScheduler: kotlinx.coroutines.test.TestCoroutineScheduler

    /**
     * One subscription, whose server list [serverGuids] a change away from the screen replaces, and in which a move is
     * stored, recorded in [moves], at once or, held by [hold], once [release] lets it, or refused, see [refusals].
     */
    private class FakeSource : MainDataSource {
        var connectionVersion = "initial"
        override fun connectionRequestVersion() = connectionVersion
        override fun isConnectionRequestCurrent(version: String) = version == connectionVersion
        override fun encodeServerLocation(guid: String, countryCode: String?, ipAddress: String?) = Unit
        val events = Channel<MainServiceEvent>(Channel.UNLIMITED)

        @Volatile
        var serverGuids = listOf("a", "b")

        /** Whether the list of every group, its id empty, is shown too, as the setting has it. */
        @Volatile
        var showAllGroup = false
        var showPrimaryGroup = false
        var primaryGuids = listOf("primary-server")
        var primaryEnabled = true
        var autoTestEnabled = true
        var cancelCount = 0
        val affiliations = ConcurrentHashMap<String, ServerAffiliationInfo>()
        val profileVersions = ConcurrentHashMap<String, String>()
        val profileParses = AtomicInteger()
        var versionedReads = false
        val requestIds = Channel<String>(Channel.UNLIMITED)
        override fun isDefaultAutoTestEnabled() = autoTestEnabled
        val testMessages = Channel<TestServiceMessage>(Channel.UNLIMITED)
        private var selectedSubscriptionId = ""

        /** The moves stored, as the group and the two guids. */
        val moves: MutableList<Triple<String, String, String>> = Collections.synchronizedList(mutableListOf())

        /** How many of the next moves the storage refuses. */
        val refusals = AtomicInteger(0)

        private val asked = AtomicInteger(0)
        private val held = ConcurrentHashMap<Int, CountDownLatch>()
        private val entered = ConcurrentHashMap<Int, CompletableDeferred<Unit>>()

        /** The move numbered [move], from 0, waits, as on a slow storage, until [release]. */
        fun hold(move: Int) {
            held[move] = CountDownLatch(1)
        }

        fun release(move: Int) = held.getValue(move).countDown()

        /** Told when the storage is asked for the move numbered [move]. */
        fun entered(move: Int): CompletableDeferred<Unit> = entered.computeIfAbsent(move) { CompletableDeferred() }

        override val mainServiceEvent: Flow<MainServiceEvent> = events.receiveAsFlow()
        override fun getSelectedSubscriptionId() = selectedSubscriptionId
        override fun setSelectedSubscriptionId(id: String) {
            selectedSubscriptionId = id
        }

        override fun getSelectServer(): String? = null
        override fun setSelectServer(guid: String) = Unit
        override fun getConfirmRemove() = false
        override fun getDoubleColumnDisplay() = false
        override fun isGroupAllDisplayEnabled() = showAllGroup
        override fun getString(resId: Int) = ""
        override fun getString(resId: Int, vararg formatArgs: Any) = ""
        override fun getStringArray(resId: Int) = emptyList<String>()
        override fun getSubscriptions() = buildList {
            if (showAllGroup) add(SubscriptionCache("", SubscriptionItem(remarks = "All")))
            add(SubscriptionCache(SUB, SubscriptionItem(remarks = "Sub")))
            if (showPrimaryGroup) add(SubscriptionCache(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, SubscriptionItem(remarks = "Primary", enabled = primaryEnabled)))
        }
        /** Shut by a test, the next reading of the list of every group waits on it after it read the group, see [readingHeld]. */
        @Volatile
        var holdNextAllRowsRead: CountDownLatch? = null
        val readingHeld = CompletableDeferred<Unit>()

        // The rows of the list of every group name the subscriptions, read here: after the group was read, before shown.
        override fun getSubscriptionItem(id: String): SubscriptionItem? {
            holdNextAllRowsRead?.let { gate ->
                holdNextAllRowsRead = null
                readingHeld.complete(Unit)
                gate.await(5, TimeUnit.SECONDS)
            }
            return null
        }
        /** Shut by a test, the next reading of a list waits on it, holding the group's load lock, see [listReadHeld]. */
        @Volatile
        var holdNextListRead: CountDownLatch? = null
        val listReadHeld = CompletableDeferred<Unit>()

        override fun getServerGuidList(groupId: String): List<String> {
            holdNextListRead?.let { gate ->
                holdNextListRead = null
                listReadHeld.complete(Unit)
                gate.await(5, TimeUnit.SECONDS)
            }
            return if (groupId == AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID) primaryGuids else serverGuids
        }
        override fun decodeServerConfig(guid: String): ProfileItem? =
            ProfileItem.create(EConfigType.VLESS).apply {
                profileParses.incrementAndGet()
                subscriptionId = if (guid == "primary-server") AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID else SUB
                remarks = profileVersions[guid] ?: guid
                description = guid
            }

        override fun readProfileForList(guid: String, previous: com.v2ray.ang.dto.entities.ProfilePayloadSnapshot?): com.v2ray.ang.dto.entities.ProfilePayloadSnapshot? =
            if (!versionedReads) super<MainDataSource>.readProfileForList(guid, previous)
            else com.v2ray.ang.handler.ProfilePayloadReader.read("$guid:${profileVersions[guid] ?: guid}", previous) { decodeServerConfig(guid) }

        override fun decodeAffiliationInfo(guid: String): ServerAffiliationInfo? = affiliations[guid]

        override fun moveServer(groupId: String, fromGuid: String, toGuid: String): Boolean {
            val move = asked.getAndIncrement()
            entered(move).complete(Unit)
            held[move]?.await(5, TimeUnit.SECONDS)
            if (refusals.getAndUpdate { maxOf(0, it - 1) } > 0) return false
            val stored = serverGuids.toMutableList()
            stored.moveItem(stored.indexOf(fromGuid), stored.indexOf(toGuid))
            serverGuids = stored
            moves += Triple(groupId, fromGuid, toGuid)
            return true
        }

        override fun removeServer(guid: String) = true
        override fun removeAllServer() = 0
        override fun removeInvalidServerByGuid(guid: String) = 0
        override fun removeInvalidServersInGroup(groupId: String) = 0
        override fun clearAllTestDelayResults(guids: List<String>) = Unit
        val persistedSorts = AtomicInteger()
        override fun sortByTestResultsForSub(subId: String) { persistedSorts.incrementAndGet() }
        override fun getSubsList() = listOf(SUB)
        override suspend fun importBatchConfig(server: String?, subscriptionId: String, updateUI: Boolean) = 0 to 0
        override fun updateConfigViaSubAll() = SubscriptionUpdateResult()
        override fun updateConfigViaSub(subscriptionCache: SubscriptionCache) = SubscriptionUpdateResult()
        override fun shareNonCustomConfigsToClipboard(guids: List<String>) = 0
        override fun share2QRCode(guid: String): Bitmap? = null
        override fun share2Clipboard(guid: String) = false
        override fun sendMsg2Service(msgId: Int, content: String) = Unit
        override fun queryServiceState() = Unit
        override fun sendMsg2TestService(msg: TestServiceMessage, requestId: String?) { testMessages.trySend(msg); requestIds.trySend(requestId.orEmpty()) }
        override fun cancelAllPing() { cancelCount++ }
        override fun testCurrentServerRealPing(requestId: String) = Unit
        override fun syncSubscriptions() = Unit
        override fun initAssets() = Unit
        override fun close() = Unit
    }

    @OptIn(ExperimentalCoroutinesApi::class)
    @BeforeEach
    fun setMainDispatcher() {
        mainScheduler = kotlinx.coroutines.test.TestCoroutineScheduler()
        Dispatchers.setMain(UnconfinedTestDispatcher(mainScheduler))
    }

    @OptIn(ExperimentalCoroutinesApi::class)
    @AfterEach
    fun resetMainDispatcher() {
        Dispatchers.resetMain()
    }

    @OptIn(ExperimentalCoroutinesApi::class)
    @Test
    fun successfulPingsMoveToTheTopBeforeTheBatchFinishes() = runBlocking {
        val source = FakeSource()
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.testAllRealPing()
        withTimeout(5_000) { source.testMessages.receive() }
        val id = source.requestIds.receive()
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("b", 80), id))
        mainScheduler.runCurrent()
        mainScheduler.advanceTimeBy(501)
        mainScheduler.runCurrent()
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.rows.firstOrNull()?.guid == "b" } }
        assertEquals(true, viewModel.uiState.value.isTesting)
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("a", 20), id))
        mainScheduler.runCurrent()
        mainScheduler.advanceTimeBy(501)
        mainScheduler.runCurrent()
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.rows.firstOrNull()?.testDelayMillis == 20L } }
        assertEquals(listOf("a", "b"), viewModel.serverGroupState(SUB).value.rows.map { it.guid })
        viewModel.cancelAllPing()
    }

    @Test
    fun queuedAndCancelledTestRetainsPreviousDiagnosticsButDoesNotConnectFromThem() = runBlocking {
        val source = FakeSource().apply {
            affiliations["a"] = ServerAffiliationInfo(testDelayMillis = 40, countryCode = "DE", ipAddress = "203.0.113.1")
        }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.onAction(MainAction.SmartConnect(quick = true))
        withTimeout(5_000) { source.testMessages.receive() }
        val row = viewModel.serverGroupState(SUB).value.rows.first { it.guid == "a" }
        assertEquals(40L, row.testDelayMillis)
        assertEquals("DE", viewModel.serverGroupState(SUB).value.servers.first { it.guid == "a" }.countryCode)
        viewModel.cancelAllPing()
        assertEquals(40L, source.affiliations["a"]?.testDelayMillis)
        assertNull(viewModel.consumeStartupConnection())
    }

    @Test
    fun quickConnectStopsAtThreeFreshSuccessesAndChoosesTheirBest() = runBlocking {
        val source = FakeSource().apply { serverGuids = listOf("a", "b", "c", "d") }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c", "d")
        viewModel.onAction(MainAction.SmartConnect(quick = true))
        withTimeout(5_000) { source.testMessages.receive() }
        val id = source.requestIds.receive()
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("d", -1), id))
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("a", 200), id))
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("b", 40), id))
        withTimeout(5_000) { viewModel.uiState.first { it.isSmartConnecting } }
        assertNull(viewModel.uiState.value.startupConnectGuid)
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("c", 90), id))
        withTimeout(5_000) { viewModel.uiState.first { it.startupConnectGuid == "b" } }
        assertEquals(false, viewModel.uiState.value.isTesting)
        assertEquals("b", viewModel.consumeStartupConnection())
        assertEquals(1, source.persistedSorts.get())
        // Late events from the cancelled batch must not start a second connection.
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("d", 1), id))
        source.events.send(MainServiceEvent.MeasureConfigFinish(id))
        assertNull(viewModel.consumeStartupConnection())
    }

    @Test
    fun bestConnectWaitsForTheBatchAndUsesAvailableSuccessesWhenFewerThanThreeWork() = runBlocking {
        val source = FakeSource()
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.onAction(MainAction.SmartConnect(quick = false))
        withTimeout(5_000) { source.testMessages.receive() }
        val id = source.requestIds.receive()
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("a", 30), id))
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("b", -1), id))
        assertNull(viewModel.consumeStartupConnection())
        source.events.send(MainServiceEvent.MeasureConfigFinish(id))
        withTimeout(5_000) { viewModel.uiState.first { it.startupConnectGuid == "a" } }
        assertEquals("a", viewModel.consumeStartupConnection())
    }

    @Test
    fun cancellingSmartConnectPreventsLateResultsFromConnecting() = runBlocking {
        val source = FakeSource()
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.onAction(MainAction.SmartConnect(quick = true))
        withTimeout(5_000) { source.testMessages.receive() }
        val id = source.requestIds.receive()
        viewModel.cancelAllPing()
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("a", 20), id))
        source.events.send(MainServiceEvent.MeasureConfigFinish(id))
        assertNull(viewModel.consumeStartupConnection())
        assertEquals(false, viewModel.uiState.value.isSmartConnecting)
    }

    @Test
    fun startupTestsThePrimarySubscriptionEvenWhenTheAggregateWasSelected() = runBlocking {
        val source = FakeSource().apply { showAllGroup = true; showPrimaryGroup = true }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        assertEquals("", viewModel.uiState.value.selectedGroupId)

        viewModel.initialize()
        val request = withTimeout(5_000) { source.testMessages.receive() }

        assertEquals(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, request.subscriptionId)
        assertEquals(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, viewModel.uiState.value.selectedGroupId)
        assertEquals(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, source.getSelectedSubscriptionId())
        assertEquals(true, viewModel.uiState.value.preparationVisible)
        viewModel.skipPreparation()
    }

    @Test
    fun startupNeverProbesMoreThanNinetyOfThreeHundredProfiles() = runBlocking {
        val source = FakeSource().apply { showPrimaryGroup = true; primaryGuids = (0 until 300).map { "candidate-$it" } }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.initialize()
        val tested = mutableListOf<String>()
        repeat(6) {
            val request = withTimeout(5_000) { source.testMessages.receive() }
            assertEquals(15, request.serverGuids.size)
            tested.addAll(request.serverGuids)
            val id = source.requestIds.receive()
            source.events.send(MainServiceEvent.MeasureConfigFinish(id))
        }
        withTimeout(5_000) { viewModel.uiState.first { !it.preparationVisible } }
        assertEquals(90, tested.distinct().size)
        assertEquals(null, source.testMessages.tryReceive().getOrNull())
        viewModel.skipPreparation()
    }

    @Test
    fun preparationSkipsDeletedDisabledAndOptedOutDefaultSubscriptions() = runBlocking {
        for (mode in listOf("deleted", "disabled", "optout")) {
            val source = FakeSource().apply { showPrimaryGroup = mode != "deleted"; primaryEnabled = mode != "disabled"; autoTestEnabled = mode != "optout" }
            val viewModel = MainViewModel(mock<Application>(), source)
            viewModel.awaitServers("a", "b")
            viewModel.initialize()
            delay(200)
            assertEquals(false, viewModel.uiState.value.preparationVisible)
            assertEquals(null, source.testMessages.tryReceive().getOrNull())
            viewModel.skipPreparation()
        }
    }

    @Test
    fun historicalStartupPingIsDisplayedButDoesNotBecomeAFreshAutoConnectCandidate() = runBlocking {
        val source = FakeSource().apply {
            showPrimaryGroup = true
            affiliations["primary-server"] = ServerAffiliationInfo(testDelayMillis = 42)
        }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.initialize()
        withTimeout(5_000) { source.testMessages.receive() }
        val id = source.requestIds.receive()
        source.events.send(MainServiceEvent.MeasureConfigFinish(id))
        withTimeout(5_000) { viewModel.uiState.first { !it.preparationVisible } }
        assertNull(viewModel.consumeStartupConnection())
        assertEquals(42L, source.affiliations["primary-server"]?.testDelayMillis)
        viewModel.skipPreparation()
    }

    @Test
    fun preparationConnectsAfterRealLatencyWithoutWaitingForLocations() = runBlocking {
        val source = FakeSource().apply { showPrimaryGroup = true }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.initialize()
        val request = withTimeout(5_000) { source.testMessages.receive() }
        assertEquals(listOf("primary-server"), request.serverGuids)
        val pingId = source.requestIds.receive()
        source.affiliations["primary-server"] = ServerAffiliationInfo(testDelayMillis = 42)
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("primary-server", 42), pingId))
        source.events.send(MainServiceEvent.MeasureConfigFinish(pingId))
        withTimeout(5_000) { viewModel.uiState.first { !it.preparationVisible } }
        assertEquals("primary-server", viewModel.uiState.value.startupConnectGuid)
        assertEquals(null, source.testMessages.tryReceive().getOrNull())
        assertEquals(42L, viewModel.serverGroupState(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID).value.servers.single().testDelayMillis)
        viewModel.skipPreparation()
    }

    @Test
    fun disconnectWhilePreparingPreventsStartupAutoConnection() = runBlocking {
        val source = FakeSource().apply { showPrimaryGroup = true }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.initialize()
        withTimeout(5_000) { source.testMessages.receive() }
        val pingId = source.requestIds.receive()
        source.connectionVersion = "manual-disconnect"
        source.affiliations["primary-server"] = ServerAffiliationInfo(testDelayMillis = 42)
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("primary-server", 42), pingId))
        source.events.send(MainServiceEvent.MeasureConfigFinish(pingId))
        withTimeout(5_000) { viewModel.uiState.first { !it.preparationVisible } }
        assertEquals(null, viewModel.consumeStartupConnection())
        viewModel.skipPreparation()
    }

    @Test
    fun serversChangedAwayFromTheScreenReloadTheirTab() = runBlocking {
        val source = FakeSource()
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")

        // An update on the subscription page or in the subscription service, or an import, replaced the configs
        source.serverGuids = listOf("a", "c", "d")
        source.events.send(MainServiceEvent.ServersChanged)

        viewModel.awaitServers("a", "c", "d")
    }

    @Test
    fun aMoveIsShownAtOnceAndStoredByTheTwoGuids() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")

        viewModel.onAction(MainAction.MoveServer(SUB, "c", "a"))
        assertEquals(listOf("c", "a", "b"), viewModel.shownServers())
        // A second move, stored after the first.
        withTimeout(5_000) { viewModel.moveServer(SUB, "a", "b")!!.join() }

        assertEquals(listOf("c", "b", "a"), viewModel.shownServers())
        assertEquals(listOf(Triple(SUB, "c", "a"), Triple(SUB, "a", "b")), source.moves.toList())
        assertEquals(listOf("c", "b", "a"), source.serverGuids)
    }

    @Test
    fun aMoveOfAProfileNotShownOrInTheListOfEveryGroupShowsAndStoresNothing() = runBlocking {
        val source = FakeSource()
        source.showAllGroup = true
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.awaitServers("a", "b", groupId = "")

        assertNull(viewModel.moveServer(SUB, "gone", "a"))
        assertNull(viewModel.moveServer(SUB, "", "a"))
        assertNull(viewModel.moveServer(SUB, "a", "a"))
        // The list of every group, shown as the others are, is no stored list to move in.
        assertNull(viewModel.moveServer("", "b", "a"))

        assertEquals(listOf("a", "b"), viewModel.shownServers())
        assertEquals(listOf("a", "b"), viewModel.shownServers(groupId = ""))
        assertEquals(emptyList<Triple<String, String, String>>(), source.moves.toList())
    }

    @Test
    fun aMoveWhileTheListIsFilteredKeepsTheProfilesFilteredOutInTheGroup() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        // As while a search ends: the list shown is still the filtered one.
        viewModel.filterConfig("^(a|c)$")
        viewModel.awaitServers("a", "c")

        withTimeout(5_000) { viewModel.moveServer(SUB, "c", "a")!!.join() }
        viewModel.filterConfig("")

        // The group shows its whole list again, in the order stored, which the move did not cut down to the shown one.
        viewModel.awaitServers("c", "a", "b")
        assertEquals(listOf("c", "a", "b"), source.serverGuids)
    }

    @Test
    fun theMovesOfADragAreStoredInTurnEvenWhenTheScreenClosesBeforeTheyAre() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val owner = ViewModelStore()
        val viewModel = ViewModelProvider(owner, MainViewModel.Factory(mock<Application>(), source))[MainViewModel::class.java]
        viewModel.awaitServers("a", "b", "c")
        source.hold(0)

        viewModel.moveServer(SUB, "c", "a")
        withTimeout(5_000) { source.entered(0).await() }
        val last = viewModel.moveServer(SUB, "b", "c")!!
        // The screen closes while the first move is being stored and the second waits for it.
        owner.clear()
        source.release(0)
        withTimeout(5_000) { last.join() }

        assertEquals(listOf(Triple(SUB, "c", "a"), Triple(SUB, "b", "c")), source.moves.toList())
        assertEquals(listOf("b", "c", "a"), source.serverGuids)
    }

    @Test
    fun aReloadWhileAMoveIsBeingStoredReadsTheGroupOnceTheMoveIsStored() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        source.hold(0)

        val move = viewModel.moveServer(SUB, "c", "a")!!
        withTimeout(5_000) { source.entered(0).await() }
        // As on a change away from the screen: the groups read anew, their cached lists dropped first.
        val reload = viewModel.setupGroupTab(forceRefresh = true)
        delay(200)
        source.release(0)
        withTimeout(5_000) {
            move.join()
            reload.join()
        }

        // Read once the move was stored, not before it: the screen does not undo the move.
        assertEquals(listOf("c", "a", "b"), viewModel.shownServers())
    }

    @Test
    fun aMoveTheStorageRefusesIsToldAndTheGroupsShownAsStored() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        assertNull(viewModel.uiState.value.moveRefusal)
        source.refusals.set(1)

        withTimeout(5_000) { viewModel.moveServer(SUB, "c", "a")!!.join() }

        // Shown at once, then, refused, to be told, and the order as stored shown again.
        val refusal = checkNotNull(viewModel.uiState.value.moveRefusal)
        viewModel.awaitServers("a", "b", "c")
        viewModel.onAction(MainAction.MoveRefusalShown(refusal))
        assertNull(viewModel.uiState.value.moveRefusal)
    }

    @Test
    fun aRefusalSetAgainRightAfterTheLastWasToldIsToldToo() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        source.refusals.set(2)

        withTimeout(5_000) { viewModel.moveServer(SUB, "c", "a")!!.join() }
        val first = checkNotNull(viewModel.uiState.value.moveRefusal)
        viewModel.awaitServers("a", "b", "c")
        withTimeout(5_000) { viewModel.moveServer(SUB, "c", "a")!!.join() }
        val second = checkNotNull(viewModel.uiState.value.moveRefusal)

        // A number of its own, so the screen tells it, and the first one's late acknowledgement does not clear it.
        assertNotEquals(first, second)
        viewModel.onAction(MainAction.MoveRefusalShown(first))
        assertEquals(second, viewModel.uiState.value.moveRefusal)
        viewModel.onAction(MainAction.MoveRefusalShown(second))
        assertNull(viewModel.uiState.value.moveRefusal)
    }

    @Test
    fun aRefusedMoveIsToldOnceTheMovesQueuedBehindItAreStoredAndNotAgain() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        source.refusals.set(1)
        source.hold(0)
        source.hold(1)

        val refused = viewModel.moveServer(SUB, "c", "a")!!
        withTimeout(5_000) { source.entered(0).await() }
        val queued = viewModel.moveServer(SUB, "b", "c")!!
        source.release(0)
        withTimeout(5_000) { refused.join() }
        // Not yet: a move queued behind the refused one is still to be stored.
        assertNull(viewModel.uiState.value.moveRefusal)

        source.release(1)
        withTimeout(5_000) { queued.join() }
        val refusal = checkNotNull(viewModel.uiState.value.moveRefusal)
        // Shown anew once both were stored: the stored order, with the queued move in it.
        viewModel.awaitServers("a", "c", "b")
        assertEquals(listOf(Triple(SUB, "b", "c")), source.moves.toList())

        viewModel.onAction(MainAction.MoveRefusalShown(refusal))
        withTimeout(5_000) { viewModel.moveServer(SUB, "c", "a")!!.join() }
        // A later move the storage takes tells nothing.
        assertNull(viewModel.uiState.value.moveRefusal)
    }

    @Test
    fun aReadingTakenBeforeAMoveShownWasStoredIsHeldBackAndTheGroupShownAnewOnceItIs() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        val readGate = CountDownLatch(1)
        source.holdNextListRead = readGate
        // The stores of both moves wait in the storage until released: settled, they would have the group read anew,
        // and shown so, before the reading is looked at.
        source.hold(0)
        source.hold(1)

        // The groups are read anew, the reading held while it holds the group's load lock; two moves are shown meanwhile,
        // their stores waiting behind it, and an update stores another profile.
        val reload = viewModel.setupGroupTab(forceRefresh = true)
        withTimeout(5_000) { source.listReadHeld.await() }
        viewModel.moveServer(SUB, "c", "a")
        val last = viewModel.moveServer(SUB, "b", "c")!!
        assertEquals(listOf("b", "c", "a"), viewModel.shownServers())
        source.serverGuids = source.serverGuids + "d"
        readGate.countDown()
        withTimeout(5_000) { reload.join() }

        // That reading, taken before the moves were stored, would undo them on the screen: it is not shown.
        assertEquals(listOf("b", "c", "a"), viewModel.shownServers())
        source.release(0)
        source.release(1)
        withTimeout(5_000) { last.join() }
        // Shown anew once both moves are stored: with the profile the update stored.
        viewModel.awaitServers("b", "c", "a", "d")
        assertEquals(listOf("b", "c", "a", "d"), source.serverGuids)
    }

    @Test
    fun aReadingIsShownHeldBackOrTakenAnewAsItsFateSays() {
        fun fate(number: Int, lastShown: Int, settled: Int, shown: Int, unsettled: Int, asSearched: Boolean = true) =
            MainViewModel.readingFate(number, lastShown, settled, shown, unsettled, asSearched)
        assertEquals(MainViewModel.ReadingFate.SHOW, fate(number = 3, lastShown = 2, settled = 1, shown = 1, unsettled = 0))
        assertEquals(MainViewModel.ReadingFate.SHOW, fate(number = 2, lastShown = 2, settled = 0, shown = 0, unsettled = 0))
        // Older than the one shown: not shown over it, whatever its moves or search.
        assertEquals(MainViewModel.ReadingFate.OVERTAKEN, fate(number = 1, lastShown = 2, settled = 1, shown = 1, unsettled = 0))
        assertEquals(MainViewModel.ReadingFate.OVERTAKEN, fate(number = 1, lastShown = 2, settled = 0, shown = 1, unsettled = 1))
        assertEquals(MainViewModel.ReadingFate.OVERTAKEN, fate(number = 1, lastShown = 2, settled = 1, shown = 1, unsettled = 0, asSearched = false))
        // A move shown since it was taken: held back while the moves are being stored, taken anew once they are.
        assertEquals(MainViewModel.ReadingFate.HOLD_UNTIL_SETTLED, fate(number = 3, lastShown = 2, settled = 1, shown = 2, unsettled = 1))
        assertEquals(MainViewModel.ReadingFate.HOLD_UNTIL_SETTLED, fate(number = 3, lastShown = 2, settled = 1, shown = 2, unsettled = 1, asSearched = false))
        assertEquals(MainViewModel.ReadingFate.READ_AGAIN, fate(number = 3, lastShown = 2, settled = 1, shown = 2, unsettled = 0))
        // Filtered for a search changed since: taken anew.
        assertEquals(MainViewModel.ReadingFate.READ_AGAIN, fate(number = 3, lastShown = 2, settled = 1, shown = 1, unsettled = 0, asSearched = false))
    }

    @Test
    fun aReadingFilteredBeforeTheSearchChangedIsTakenAnewForTheNewOne() = runBlocking {
        val source = FakeSource()
        source.showAllGroup = true
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", groupId = "")
        source.holdNextAllRowsRead = CountDownLatch(1)
        val gate = source.holdNextAllRowsRead!!

        // A reading of the list of every group, filtered for no search, held before it is shown.
        viewModel.subscriptionIdChanged("")
        withTimeout(5_000) { source.readingHeld.await() }
        // The search changes, and the filter shows the cached list for it.
        viewModel.filterConfig("^a$")
        viewModel.awaitServers("a", groupId = "")
        gate.countDown()

        // The reading let go, filtered for the old search, is not shown as it is: it is taken and filtered anew.
        delay(500)
        assertEquals(listOf("a"), viewModel.shownServers(groupId = ""))
    }

    @Test
    fun aReadingOlderThanTheOneShownIsNotShownOverIt() = runBlocking {
        val source = FakeSource()
        source.showAllGroup = true
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", groupId = "")
        source.holdNextAllRowsRead = CountDownLatch(1)
        val gate = source.holdNextAllRowsRead!!

        // A reading of the list of every group, held after it read [a, b], before it is shown.
        viewModel.subscriptionIdChanged("")
        withTimeout(5_000) { source.readingHeld.await() }
        // A newer one, after an update stored c, is shown first.
        source.serverGuids = listOf("a", "b", "c")
        viewModel.reloadAllGroups(listOf(""))
        viewModel.awaitServers("a", "b", "c", groupId = "")
        gate.countDown()

        // The older reading, let go, is not shown over the newer one.
        delay(300)
        assertEquals(listOf("a", "b", "c"), viewModel.shownServers(groupId = ""))
    }

    @Test
    fun aRefusalWithAReadingHeldBackIsToldAndTheGroupsShownAsStored() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        source.refusals.set(1)
        val readGate = CountDownLatch(1)
        source.holdNextListRead = readGate
        // As above: the stores wait until released, so that nothing settles them before the reading is looked at.
        source.hold(0)
        source.hold(1)

        // A reading held while it holds the group's load lock, two moves queued behind it, the first to be refused.
        val reload = viewModel.setupGroupTab(forceRefresh = true)
        withTimeout(5_000) { source.listReadHeld.await() }
        viewModel.moveServer(SUB, "c", "a")
        val last = viewModel.moveServer(SUB, "b", "c")!!
        source.serverGuids = source.serverGuids + "d"
        readGate.countDown()
        withTimeout(5_000) { reload.join() }
        // The reading, taken before the moves were settled, is held back.
        assertEquals(listOf("b", "c", "a"), viewModel.shownServers())
        source.release(0)
        source.release(1)
        withTimeout(5_000) { last.join() }

        // Told once both are settled, and the groups shown as stored: the second move made, the first one not.
        assertNotEquals(null, viewModel.uiState.value.moveRefusal)
        viewModel.awaitServers("a", "c", "b", "d")
        assertEquals(listOf("a", "c", "b", "d"), source.serverGuids)
    }

    @Test
    fun theFilterShowingTheCachedListWhileAMoveIsBeingStoredIsHeldBackUntilItIs() = runBlocking {
        val source = FakeSource()
        source.serverGuids = listOf("a", "b", "c")
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b", "c")
        source.hold(0)

        val move = viewModel.moveServer(SUB, "c", "a")!!
        withTimeout(5_000) { source.entered(0).await() }
        // The filter shows the cached lists after a pause; the cached list of the group is from before the move. Shown,
        // it would put [a, c] up, the move undone.
        viewModel.filterConfig("^(a|c)$")
        delay(1_000)
        assertEquals(listOf("c", "a", "b"), viewModel.shownServers())

        source.release(0)
        withTimeout(5_000) { move.join() }
        // Shown anew once the move is stored, filtered: the move kept, b filtered out.
        viewModel.awaitServers("c", "a")
        assertEquals(listOf("c", "a", "b"), source.serverGuids)
    }

    @Test
    fun tabCacheReusesUnchangedProfilesButReadsFreshAffiliationAndAggregateOrder() = runBlocking {
        val source = FakeSource().apply { showAllGroup = true; versionedReads = true }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.awaitServers("a", "b", groupId = "")
        val parsed = source.profileParses.get()
        source.affiliations["a"] = ServerAffiliationInfo(testDelayMillis = 42, countryCode = "DE")
        viewModel.subscriptionIdChanged(SUB)
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.servers.firstOrNull()?.countryCode == "DE" } }
        assertEquals(parsed, source.profileParses.get())
        source.profileVersions["a"] = "edited"
        viewModel.subscriptionIdChanged(SUB)
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.servers.firstOrNull()?.profile?.remarks == "edited" } }
        assertEquals(parsed + 1, source.profileParses.get())
        withTimeout(5_000) { viewModel.moveServer(SUB, "b", "a")!!.join() }
        viewModel.subscriptionIdChanged("")
        viewModel.awaitServers("b", "a", groupId = "")
        assertEquals("edited", viewModel.serverGroupState("").value.servers.last().profile.remarks)
        assertEquals("DE", viewModel.serverGroupState("").value.servers.last().countryCode)
        source.serverGuids = listOf("a")
        viewModel.subscriptionIdChanged("")
        viewModel.awaitServers("a", groupId = "")
    }

    @Test
    fun cancelledLocationDiagnosticsReconcileSavedResultsInGroupAndAggregate() = runBlocking {
        val source = FakeSource().apply { showAllGroup = true; versionedReads = true }
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.awaitServers("a", "b", groupId = "")
        viewModel.testAllLocations(SUB)
        withTimeout(5_000) { source.testMessages.receive() }
        val requestId = source.requestIds.receive()
        source.affiliations["a"] = ServerAffiliationInfo(countryCode = "FR", ipAddress = "203.0.113.7")
        viewModel.cancelAllPing()
        source.events.send(MainServiceEvent.MeasureConfigCancelled(requestId))
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.servers.firstOrNull()?.countryCode == "FR" } }
        withTimeout(5_000) { viewModel.serverGroupState("").first { it.servers.firstOrNull()?.countryCode == "FR" } }
        assertEquals(false, viewModel.uiState.value.isTesting)
        assertNull(viewModel.consumeStartupConnection())
        assertEquals(0, source.persistedSorts.get())
    }

    @Test
    fun lateCancelAcknowledgementDoesNotResetNewerTest() = runBlocking {
        val source = FakeSource()
        val viewModel = MainViewModel(mock<Application>(), source)
        viewModel.awaitServers("a", "b")
        viewModel.testAllLocations(SUB)
        withTimeout(5_000) { source.testMessages.receive() }
        val previous = source.requestIds.receive()
        viewModel.cancelAllPing()
        viewModel.testAllRealPing()
        withTimeout(5_000) { source.testMessages.receive() }
        val current = source.requestIds.receive()
        source.events.send(MainServiceEvent.MeasureConfigCancelled(previous))
        withTimeout(5_000) { viewModel.uiState.first { it.isTesting } }
        source.events.send(MainServiceEvent.MeasureConfigSuccess(com.v2ray.ang.dto.RealPingResult("a", 55), current))
        mainScheduler.runCurrent()
        mainScheduler.advanceTimeBy(501)
        mainScheduler.runCurrent()
        withTimeout(5_000) { viewModel.serverGroupState(SUB).first { it.servers.firstOrNull()?.testDelayMillis == 55L } }
        assertEquals(true, viewModel.uiState.value.isTesting)
        viewModel.cancelAllPing()
    }

    private fun MainViewModel.shownServers(groupId: String = SUB) = serverGroupState(groupId).value.servers.map(ServersCache::guid)

    private suspend fun MainViewModel.awaitServers(vararg guids: String, groupId: String = SUB) {
        withTimeout(5_000) {
            serverGroupState(groupId).first { state -> state.servers.map(ServersCache::guid) == guids.toList() }
        }
    }

    private companion object {
        const val SUB = "sub"
    }
}

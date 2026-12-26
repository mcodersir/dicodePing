package com.v2ray.ang.ui.main

import android.app.Application
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AutomaticConnectionCheck
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.dto.ConnectionTestResult
import com.v2ray.ang.dto.GroupMapItem
import com.v2ray.ang.dto.LocateTarget
import com.v2ray.ang.dto.RealPingResult
import com.v2ray.ang.dto.TestServiceMessage
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.dto.entities.ProfilePayloadSnapshot
import com.v2ray.ang.dto.entities.ServersCache
import com.v2ray.ang.dto.entities.SubscriptionCache
import com.v2ray.ang.extension.delay
import com.v2ray.ang.extension.isComplexType
import com.v2ray.ang.extension.matchesPattern
import com.v2ray.ang.extension.moveItem
import com.v2ray.ang.ui.base.BaseViewModel
import com.v2ray.ang.util.LogUtil
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import java.util.regex.PatternSyntaxException

private fun applyTestDelayResults(
    servers: List<ServersCache>,
    updates: Map<String, Long>,
): List<ServersCache> = servers.map { server ->
    val delayMillis = updates[server.guid]
    if (delayMillis == null || delayMillis == server.testDelayMillis) {
        server
    } else {
        server.copy(testDelayMillis = delayMillis)
    }
}

private fun applyTestDelayResultsToRows(
    rows: List<ServerRowUiModel>,
    updates: Map<String, Long>,
): List<ServerRowUiModel> = rows.map { row ->
    val delayMillis = updates[row.guid]
    if (delayMillis == null || delayMillis == row.testDelayMillis) {
        row
    } else {
        row.copy(testDelayMillis = delayMillis)
    }
}

class MainViewModel(
    application: Application,
    private val dataSource: MainDataSource
) : BaseViewModel(application) {

    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
    private val defaultDispatcher: CoroutineDispatcher = Dispatchers.Default
    private val preloadDispatcher: CoroutineDispatcher = Dispatchers.IO.limitedParallelism(1)

    // ---------- UI state ----------
    private val _uiState = MutableStateFlow(
        MainUiState(
            selectedGroupId = dataSource.getSelectedSubscriptionId(),
            selectedGuid = dataSource.getSelectServer(),
            confirmRemove = dataSource.getConfirmRemove(),
            doubleColumnDisplay = dataSource.getDoubleColumnDisplay()
        )
    )
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    // ---------- Keyword filtering ----------
    @Volatile
    private var keywordFilter: String = ""
    private var filterJob: Job? = null
    private data class SmartSession(val requestId: String, val version: String, val quick: Boolean,
        val samples: MutableMap<String, Long> = linkedMapOf(), var finishing: Boolean = false)
    private var smartSession: SmartSession? = null
    private var smartDeadline: Job? = null

    private fun startSmartConnect(quick: Boolean) {
        skipPreparation()
        if (uiState.value.isRunning) return
        testAllRealPing(smartQuick = quick)
    }

    private suspend fun finishSmartConnect(requestId: String) {
        val session = smartSession?.takeIf { it.requestId == requestId } ?: return
        if (session.finishing) return
        session.finishing = true
        // The deadline may be calling us: never cancel our own coroutine during cleanup.
        val deadline = smartDeadline
        smartDeadline = null
        if (deadline != currentCoroutineContext()[Job]) deadline?.cancel()
        testRequests.bulk?.takeIf { it.id == requestId }?.let { request ->
            flushPendingTestResults(request)
            withContext(ioDispatcher) { dataSource.sortByTestResultsForSub(request.groupId) }
        }
        if (smartSession !== session) return
        smartSession = null
        cancelAllPing()
        val best = session.samples.minByOrNull { it.value }?.key
        if (best == null) { toast(R.string.connection_not_connected); return }
        if (uiState.value.isRunning || !dataSource.isConnectionRequestCurrent(session.version)) return
        startupRequestVersion = session.version
        selectForConnection(best)
        _uiState.update { it.copy(startupConnectGuid = best) }
    }

    // ---------- Groups & cache ----------
    private val cacheMutex = Mutex()
    private val groupDataCache = mutableMapOf<String, List<ServersCache>>()
    private val groupUiFlows = ConcurrentHashMap<String, MutableStateFlow<ServerGroupUiState>>()
    private val groupLoadMutexes = ConcurrentHashMap<String, Mutex>()
    private val serverOrderPersistenceJobs = mutableMapOf<String, Job>()

    /**
     * PattNG: per group, the moves asked for and not stored yet, and the groups one of whose moves the storage refused,
     * see [moveServer]. Concurrent, as a move's job may end on the thread its store ended on, as under an unconfined
     * dispatcher.
     */
    private val unstoredMoves = ConcurrentHashMap<String, Int>()
    private val refusedMoveGroups: MutableSet<String> = ConcurrentHashMap.newKeySet()

    /** PattNG: the number the last refusal of a move to be told got, see [MainUiState.moveRefusal]. */
    private val moveRefusals = AtomicInteger()

    /**
     * PattNG: per group, the moves shown, and those settled, stored or refused, see [storeMove]. A reading of a group
     * taken before every move shown was settled is held back, see [updateGroupUi], and the group is shown anew once its
     * moves are, see [moveServer]; [groupsReadEarly] names the groups waiting for that. A move is shown, and a reading
     * shown or held back, under [groupShowLock], one at a time.
     */
    private val shownMoves = ConcurrentHashMap<String, Int>()
    private val settledMoves = ConcurrentHashMap<String, Int>()
    private val groupsReadEarly: MutableSet<String> = ConcurrentHashMap.newKeySet()
    private val groupShowLock = Any()

    /**
     * PattNG: per group, the number the last reading got, in the order the readings were taken, which the cached list,
     * written with it, is too, and the number of the reading shown last: a reading older than the one shown is not
     * shown over it, see [updateGroupUi].
     */
    private val readingNumbers = ConcurrentHashMap<String, Int>()
    private val shownReadings = ConcurrentHashMap<String, Int>()

    private var setupGroupJob: Job? = null
    private var preloadJob: Job? = null
    private var selectedGroupLoadJob: Job? = null
    private var reloadJob: Job? = null
    private var testResultFlushJob: Job? = null
    private val pendingTestResults = linkedMapOf<String, Long>()
    private val freshTestResults = ConcurrentHashMap<String, Long>()

    private val testRequests = MainTestRequests()
    // Kept only until a worker's terminal acknowledgement. It can update persisted diagnostics,
    // but ownership has already been revoked, so it can never become a fresh connection candidate.
    private val cancelledBulkGroups = LinkedHashMap<String, String>()
    private val bulkReadGeneration = AtomicInteger()
    private var bulkTestJob: Job? = null
    private var speedTestJob: Job? = null
    private data class ProfileSpeed(val text: String, val downloadMbps: Double?)
    private val speedResults = ConcurrentHashMap<String, ProfileSpeed>()
    private var startupLocationGroup: String? = null
    private var startupTestTargets: Set<String> = emptySet()
    private var startupRequestVersion: String? = null
    private var startupJob: Job? = null
    private var startupStarted = false
    private var preparationDone: CompletableDeferred<Unit>? = null
    private var diagnosticMode: String? = null

    private val initialPageReady = CompletableDeferred<Unit>()

    /**
     * PattNG: the names the Aether editor gives the WARP protocols, which the rows of Aether profiles show. Declared
     * before init, whose work off the main thread reads it: a delegate declared after it may not be there yet.
     */
    private val aetherProtocolLabel by lazy {
        aetherProtocolLabels(
            dataSource.getStringArray(R.array.aether_protocol_entries),
            dataSource.getStringArray(R.array.aether_protocol_values),
        )
    }

    private val automaticConnectionCheck = AutomaticConnectionCheck()
    private var automaticConnectionCheckJob: Job? = null

    // ---------- Service events ----------
    init {
        collectServiceEvents()
        setupGroupTab()
    }

    private fun collectServiceEvents() {
        viewModelScope.launch {
            dataSource.mainServiceEvent.collect { event ->
                handleServiceEvent(event)
            }
        }
    }

    private fun handleServiceEvent(event: MainServiceEvent) {
        when (event) {
            MainServiceEvent.StateRunning -> updateRunningState(true, clearTestingText = false)
            MainServiceEvent.StateNotRunning -> updateRunningState(false, clearTestingText = false)
            is MainServiceEvent.StateStartSuccess -> {
                if (event.version.isNotEmpty() && !dataSource.isConnectionRequestCurrent(event.version)) return
                toastSuccess(R.string.toast_services_success)
                com.v2ray.ang.ui.settings.MockGpsController.onVpnConnected(getApplication())
                val version = event.version
                // An in-flight manual probe owns its result; a ready broadcast must not
                // invalidate it just to make room for an automatic one.
                updateRunningState(true, clearTestingText = !testRequests.isTesting)
                val generation = event.automaticGeneration
                if (generation != null && automaticConnectionCheck.claimReady(version, dataSource.isConnectionRequestCurrent(version))) {
                    scheduleAutomaticConnectionCheck(version, generation)
                }
            }

            is MainServiceEvent.StateStartFailure -> {
                // The daemon attaches a reason only when it is a localized resource string, e.g.
                // the Aether core stopping or missing on this ABI; the generic text is the fallback.
                if (!event.message.isNullOrBlank()) {
                    toastError(event.message)
                } else {
                    toastError(R.string.toast_services_failure)
                }
                updateRunningState(false)
            }

            is MainServiceEvent.StateConnecting -> {
                automaticConnectionCheckJob?.cancel()
                _uiState.update { it.copy(isRunning = true, status = MainStatus.Connecting(event.message)) }
            }

            is MainServiceEvent.TrafficStats -> _uiState.update { it.copy(trafficUplink = event.uplink, trafficDownlink = event.downlink) }
            MainServiceEvent.StateStopSuccess -> updateRunningState(false)
            is MainServiceEvent.MeasureDelayResult -> {
                if (!uiState.value.isRunning || !testRequests.completeCurrent(event.requestId)) return
                if (AutomaticConnectionCheck.requestVersion(event.requestId)?.let {
                        !dataSource.isConnectionRequestCurrent(it)
                    } == true) {
                    resetTestStatus()
                    return
                }
                _uiState.update { it.copy(isTesting = testRequests.isTesting, status = MainStatus.ConnectionTest(event.result)) }
            }

            is MainServiceEvent.MeasureConfigSuccess -> {
                val request = testRequests.bulk?.takeIf { it.id == event.requestId } ?: return
                if (diagnosticMode == null) queueTestResult(event.result, request)
            }

            is MainServiceEvent.MeasureConfigNotify -> {
                if (event.requestId == testRequests.bulk?.id) {
                    _uiState.update { it.copy(status = MainStatus.TestProgress(event.progress), preparationProgress = event.progress) }
                }
            }

            is MainServiceEvent.MeasureConfigFinish -> {
                cancelledBulkGroups.remove(event.requestId)?.let { groupId ->
                    refreshCancelledResults(groupId)
                    return
                }
                val request = testRequests.bulk?.takeIf { it.id == event.requestId } ?: return
                val scheduledFlush = testResultFlushJob
                testResultFlushJob = viewModelScope.launch {
                    scheduledFlush?.cancelAndJoin()
                    if (testRequests.bulk?.id != request.id) return@launch
                    flushPendingTestResults(request)
                    onTestsFinished(request.id)
                }
            }

            is MainServiceEvent.MeasureDelayCancelled -> {
                if (testRequests.completeCurrent(event.requestId)) resetTestStatus()
            }

            is MainServiceEvent.MeasureConfigCancelled -> {
                cancelledBulkGroups.remove(event.requestId)?.let { groupId ->
                    refreshCancelledResults(groupId)
                    return
                }
                if (smartSession?.requestId == event.requestId) {
                    viewModelScope.launch { finishSmartConnect(event.requestId) }
                    return
                }
                testRequests.completeBulk(event.requestId)?.let { request ->
                    cancelPendingTestResults()
                    diagnosticMode = null
                    resetTestStatus()
                    preparationDone?.complete(Unit)
                    refreshCancelledResults(request.groupId)
                }
            }

            MainServiceEvent.ServersChanged -> setupGroupTab(forceRefresh = true)
        }
    }

    private fun queueTestResult(result: RealPingResult, request: MainTestRequests.Bulk) {
        pendingTestResults[result.guid] = result.delayMillis
        freshTestResults[result.guid] = result.delayMillis
        smartSession?.takeIf { it.requestId == request.id }?.let { session ->
            if (result.delayMillis > 0 && (!session.quick || session.samples.size < 3)) session.samples[result.guid] = result.delayMillis
            if (session.quick && session.samples.size >= 3) {
                viewModelScope.launch { finishSmartConnect(request.id) }
            }
        }
        if (testResultFlushJob?.isActive == true) return

        testResultFlushJob = viewModelScope.launch {
            while (pendingTestResults.isNotEmpty()) {
                delay(TEST_RESULT_FLUSH_INTERVAL_MS)
                flushPendingTestResults(request)
            }
        }
    }

    private suspend fun flushPendingTestResults(request: MainTestRequests.Bulk) {
        if (pendingTestResults.isEmpty()) return
        if (testRequests.bulk?.id != request.id) return

        val updates = cacheMutex.withLock {
            val drained = pendingTestResults.toMap()
            pendingTestResults.clear()
            groupDataCache[request.groupId]?.let { cached ->
                groupDataCache[request.groupId] = applyTestDelayResults(cached, drained).sortedBy { if (it.testDelayMillis > 0) it.testDelayMillis else Long.MAX_VALUE }
            }
            drained
        }
        if (updates.isEmpty()) return
        if (testRequests.bulk?.id != request.id) return
        mutableServerGroupState(request.groupId).update { current ->
            current.copy(
                servers = applyTestDelayResults(current.servers, updates).sortedBy { if (it.testDelayMillis > 0) it.testDelayMillis else Long.MAX_VALUE },
                rows = applyTestDelayResultsToRows(current.rows, updates).sortedBy { if (it.testDelayMillis > 0) it.testDelayMillis else Long.MAX_VALUE },
            )
        }
    }

    internal fun formatStatus(status: MainStatus): String = when (status) {
        MainStatus.Disconnected -> dataSource.getString(R.string.connection_not_connected)
        MainStatus.Connected -> dataSource.getString(R.string.connection_connected)
        is MainStatus.Connecting -> status.message
        is MainStatus.SpeedResult -> dataSource.getString(R.string.connection_speed_result,
            status.downloadMbps?.let { String.format(java.util.Locale.ROOT, "%.2f", it) } ?: "—",
            status.uploadMbps?.let { String.format(java.util.Locale.ROOT, "%.2f", it) } ?: "—")
        MainStatus.Testing -> dataSource.getString(R.string.connection_test_testing)
        is MainStatus.TestProgress -> dataSource.getString(
            R.string.connection_running_task_left,
            status.progress
        )

        is MainStatus.ConnectionTest -> formatConnectionTestResult(status.result)
    }

    private fun formatConnectionTestResult(result: ConnectionTestResult): String {
        return if (result.delayMillis >= 0) {
            val delay = dataSource.getString(R.string.server_test_delay_value, result.delayMillis)
            dataSource.getString(R.string.connection_test_available, delay)
        } else {
            val detail = result.errorMessage.ifBlank {
                dataSource.getString(R.string.connection_test_empty_message)
            }
            dataSource.getString(R.string.connection_test_error, detail)
        }
    }

    // ---------- Public state accessors ----------
    internal fun serverGroupState(groupId: String): StateFlow<ServerGroupUiState> =
        mutableServerGroupState(groupId).asStateFlow()

    private fun mutableServerGroupState(groupId: String): MutableStateFlow<ServerGroupUiState> =
        groupUiFlows.computeIfAbsent(groupId) { MutableStateFlow(ServerGroupUiState()) }

    private fun currentServers(): List<ServersCache> =
        mutableServerGroupState(uiState.value.selectedGroupId).value.servers

    // ---------- Action handler ----------
    fun onAction(action: MainAction) {
        when (action) {
            MainAction.Initialize -> initialize()
            MainAction.RefreshServiceState -> dataSource.queryServiceState()
            MainAction.RefreshGroups -> setupGroupTab(forceRefresh = true)
            MainAction.TestAllServers -> testAllRealPing(true)
            MainAction.TestRealAllServers -> testAllRealPing()
            is MainAction.SmartConnect -> startSmartConnect(action.quick)
            MainAction.TestAllLocations -> testAllLocations()
            MainAction.RescanAether -> rescanAether()
            MainAction.DiscoverFinalMask -> discoverFinalMask()
            MainAction.TestAllSecurity -> testAllSecurity()
            MainAction.TestAllSanctions -> testAllSanctions()
            is MainAction.TestServerSpeed -> {
                if (uiState.value.isRunning && uiState.value.selectedGuid == action.guid) testConnectionSpeed()
                else toast(dataSource.getString(R.string.connection_not_connected))
            }
            MainAction.TestSpeed -> testConnectionSpeed()
            MainAction.CancelTesting -> cancelAllPing()
            MainAction.RemoveAllServers -> removeAllServerAsync()
            MainAction.RemoveDuplicateServers -> removeDuplicateServerAsync()
            MainAction.RemoveInvalidServers -> removeInvalidServerAsync()
            MainAction.SortByTestResults -> sortByTestResultsAsync()
            MainAction.UpdateSubscriptions -> importConfigViaSub()
            MainAction.ExportAll -> exportAllAsync()
            is MainAction.SelectGroup -> subscriptionIdChanged(action.groupId)
            is MainAction.SelectServer -> updateSelectedGuid(action.guid)
            is MainAction.RemoveServer -> removeServerAndRefresh(action.guid)
            is MainAction.MoveServer -> moveServer(action.groupId, action.fromGuid, action.toGuid)
            is MainAction.Search -> filterConfig(action.query)
            is MainAction.ImportBatchConfig -> importBatchConfig(action.configText)
            MainAction.LocateHandled -> consumeLocateTarget()
            is MainAction.MoveRefusalShown -> _uiState.update {
                if (it.moveRefusal == action.refusal) it.copy(moveRefusal = null) else it
            }
            is MainAction.ShareQRCode -> {
                val bitmap = dataSource.share2QRCode(action.guid)
                _uiState.update { it.copy(shareQRCodeBitmap = bitmap) }
            }

            MainAction.DismissQRCodeDialog -> {
                _uiState.update { it.copy(shareQRCodeBitmap = null) }
            }

            MainAction.ToggleService,
            is MainAction.ConnectServer,
            MainAction.TestCurrentServer,
            MainAction.ImportQRcode,
            MainAction.ImportClipboard,
            MainAction.ImportConfigLocal,
            is MainAction.ImportManually,
            MainAction.RestartService,
            MainAction.LocateSelectedServer,
            is MainAction.EditServer,
            is MainAction.ShareClipboard,
            is MainAction.ShareFullContent -> {
                // Handled by Activity via its onAction lambda
            }
        }
    }

    // ---------- Initialization ----------
    fun initialize() {
        if (startupStarted) return
        startupStarted = true
        startupRequestVersion = dataSource.connectionRequestVersion()
        startupJob = viewModelScope.launch(preloadDispatcher) {
            try {
                initialPageReady.await()
                dataSource.initAssets()
                dataSource.syncSubscriptions()
                val primary = dataSource.getSubscriptions().firstOrNull { it.guid == AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID }
                if (primary == null || !primary.subscription.enabled || !dataSource.isDefaultAutoTestEnabled() || uiState.value.isRunning) return@launch
                _uiState.update { it.copy(preparationVisible = true, preparationStage = "refresh", preparationProgress = "") }
                val completed = withTimeoutOrNull(70_000L) {
                    dataSource.updateConfigViaSub(primary)
                    currentCoroutineContext().ensureActive()
                    val prepared: SubscriptionCache = primary
                    if (dataSource.getServerGuidList(primary.guid).isEmpty()) toast(R.string.dicode_primary_empty)
                    dataSource.setSelectedSubscriptionId(prepared.guid)
                    _uiState.update { it.copy(selectedGroupId = prepared.guid, preparationStage = "latency") }
                    setupGroupTab(forceRefresh = true).join()
                    // Probe at most 90 candidates, in small waves. Stop as soon as a wave
                    // supplies a working tunnel; do not wait for locations or unused profiles.
                    val remaining = loadGroup(prepared.guid, forceRefresh = true).servers.take(90).map { it.guid }.toMutableList()
                    while (remaining.isNotEmpty()) {
                        val batch = remaining.take(15)
                        remaining.removeAll(batch.toSet())
                        preparationDone = CompletableDeferred()
                        withContext(Dispatchers.Main) {
                            startupLocationGroup = prepared.guid
                            testAllRealPing(maxServers = 90, startupGuids = batch)
                            if (!testRequests.isTesting) preparationDone?.complete(Unit)
                        }
                        preparationDone?.await()
                        val best = withContext(ioDispatcher) {
                            loadGroup(prepared.guid, forceRefresh = true).servers
                                .filter { it.guid in batch && (freshTestResults[it.guid] ?: -1) > 0 }.minByOrNull { it.testDelayMillis }
                        }
                        if (best != null) {
                            if (startupRequestVersion?.let { dataSource.isConnectionRequestCurrent(it) } == true) {
                                selectForConnection(best.guid)
                                _uiState.update { it.copy(startupConnectGuid = best.guid) }
                            }
                            break
                        }
                    }
                    true
                }
                if (completed == null) {
                    // Keep samples completed before the deadline, including a partial wave.
                    withContext(Dispatchers.Main) {
                        testRequests.bulk?.let { flushPendingTestResults(it) }
                        cancelAllPing()
                    }
                    val best = withContext(ioDispatcher) {
                        loadGroup(uiState.value.selectedGroupId, forceRefresh = true).servers
                            .filter { it.guid in startupTestTargets && (freshTestResults[it.guid] ?: -1) > 0 }
                            .minByOrNull { it.testDelayMillis }
                    }
                    if (best != null && startupRequestVersion?.let(dataSource::isConnectionRequestCurrent) == true) {
                        selectForConnection(best.guid)
                        _uiState.update { it.copy(startupConnectGuid = best.guid) }
                    }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                LogUtil.e(AppConfig.TAG, "Default subscription preparation failed", error)
            } finally {
                startupLocationGroup = null
                preparationDone = null
                _uiState.update { it.copy(preparationVisible = false, preparationStage = "", preparationProgress = "") }
            }
        }
    }

    fun consumeStartupConnection(): String? { val guid = _uiState.value.startupConnectGuid; _uiState.update { it.copy(startupConnectGuid = null) }; return guid?.takeIf { startupRequestVersion?.let(dataSource::isConnectionRequestCurrent) == true } }

    fun skipPreparation() {
        startupJob?.cancel()
        startupLocationGroup = null
        preparationDone?.complete(Unit)
        cancelAllPing()
        _uiState.update { it.copy(preparationVisible = false) }
    }

    fun selectForConnection(guid: String) { dataSource.setSelectServer(guid); _uiState.update { it.copy(selectedGuid = guid) } }

    fun refreshUiSettings() {
        _uiState.update {
            it.copy(
                confirmRemove = dataSource.getConfirmRemove(),
                doubleColumnDisplay = dataSource.getDoubleColumnDisplay()
            )
        }
    }

    // ---------- Group & server loading ----------
    private suspend fun buildServersCache(guids: List<String>, previous: List<ServersCache>?): List<ServersCache> {
        val priorByGuid = previous?.associateBy { it.guid }.orEmpty()
        return guids.mapNotNull { guid ->
            currentCoroutineContext().ensureActive()
            val prior = priorByGuid[guid]?.let { ProfilePayloadSnapshot(it.profile, it.profileRevision) }
            val payload = dataSource.readProfileForList(guid, prior) ?: return@mapNotNull null
            // Affiliations are independently persisted by the test/VPN processes: never reuse them blindly.
            val affiliation = dataSource.decodeAffiliationInfo(guid)
            ServersCache(
                guid = guid,
                profile = payload.profile.copy(),
                testDelayMillis = affiliation?.testDelayMillis ?: 0L,
                countryCode = affiliation?.countryCode,
                ipAddress = affiliation?.ipAddress,
                sanctionsAccessible = affiliation?.sanctionsAccessible,
                sanctionsPassed = affiliation?.sanctionsPassed ?: 0,
                sanctionsTotal = affiliation?.sanctionsTotal ?: 0,
                profileRevision = payload.revision,
            )
        }
    }

    /**
     * PattNG: the servers of a group as read, with how many of its moves were settled then, and the number of the reading,
     * see [updateGroupUi].
     */
    private class GroupReading(val servers: List<ServersCache>, val settledMoves: Int, val number: Int)

    private suspend fun loadGroup(
        groupId: String,
        forceRefresh: Boolean = false
    ): GroupReading {
        val loadMutex = groupLoadMutexes.computeIfAbsent(groupId) { Mutex() }
        return loadMutex.withLock {
            val previous = if (forceRefresh) null else cacheMutex.withLock { groupDataCache[groupId] }
            // Re-read the authoritative index, including aggregate order, and validate each
            // stored profile's current payload. The old nested return only returned from the
            // inner mutex and prevented any cache reuse. Never reuse stale affiliation data.
            val servers = buildServersCache(dataSource.getServerGuidList(groupId), previous)
            currentCoroutineContext().ensureActive()
            // PattNG: under the group's load lock, which a move is stored under too, see [storeMove], and numbered in turn.
            cacheMutex.withLock {
                groupDataCache[groupId] = servers
                val number = readingNumbers.merge(groupId, 1, Int::plus)!!
                GroupReading(servers, settledMoves.getOrDefault(groupId, 0), number)
            }
        }
    }

    private fun applyKeywordFilter(servers: List<ServersCache>, filter: String): List<ServersCache> {
        val keyword = filter.trim()
        if (keyword.isEmpty()) return servers
        val regex = try {
            Regex(keyword, RegexOption.IGNORE_CASE)
        } catch (_: PatternSyntaxException) {
            return servers
        }
        return servers.filter { cache ->
            val profile = cache.profile
            profile.remarks.matchesPattern(regex, keyword) ||
                    profile.description.orEmpty().matchesPattern(regex, keyword) ||
                    profile.server.orEmpty().matchesPattern(regex, keyword) ||
                    profile.configType.name.matchesPattern(regex, keyword)
        }
    }

    /**
     * Shows [reading] of the group [groupId]. PattNG: as [readingFate] decides: not over a newer reading shown, and not
     * when a move of the group was shown that was not settled when the group was read, which the reading would undo on
     * the screen; the group is then shown anew once its moves are settled, see [moveServer], or at once when they are
     * by now. Nor when the search changed while it was filtered: the group is then read and filtered anew.
     */
    private fun updateGroupUi(groupId: String, reading: GroupReading) {
        val filter = keywordFilter
        val filteredServers = applyKeywordFilter(reading.servers, filter)
        val state = ServerGroupUiState(
            servers = filteredServers,
            rows = buildServerRows(groupId, filteredServers)
        )
        val readAgain = synchronized(groupShowLock) {
            val fate = readingFate(
                number = reading.number,
                lastShown = shownReadings.getOrDefault(groupId, 0),
                settledWhenRead = reading.settledMoves,
                shownMoves = shownMoves.getOrDefault(groupId, 0),
                unsettledMoves = unstoredMoves.getOrDefault(groupId, 0),
                filteredAsSearched = filter == keywordFilter,
            )
            when (fate) {
                ReadingFate.SHOW -> {
                    shownReadings[groupId] = reading.number
                    mutableServerGroupState(groupId).value = state
                }
                ReadingFate.HOLD_UNTIL_SETTLED -> groupsReadEarly += groupId
                ReadingFate.OVERTAKEN, ReadingFate.READ_AGAIN -> Unit
            }
            fate == ReadingFate.READ_AGAIN
        }
        if (readAgain) viewModelScope.launch { showGroupAnew(groupId) }
    }

    /** PattNG: reads the group [groupId] anew and shows it, see [updateGroupUi]. */
    private suspend fun showGroupAnew(groupId: String) {
        val reading = withContext(ioDispatcher) { loadGroup(groupId) }
        withContext(defaultDispatcher) { updateGroupUi(groupId, reading) }
    }

    private fun buildServerRows(groupId: String, servers: List<ServersCache>): List<ServerRowUiModel> {
        val subscriptionRemarks = if (groupId.isEmpty()) {
            servers.asSequence()
                .map { it.profile.subscriptionId }
                .filter { it.isNotEmpty() }
                .distinct()
                .associateWith { subscriptionId ->
                    dataSource.getSubscriptionItem(subscriptionId)?.remarks.orEmpty()
                }
        } else {
            emptyMap()
        }
        return servers.map { server ->
            val currentSpeed = speedResults[server.guid]
            val savedSpeed = if (currentSpeed == null) dataSource.decodeAffiliationInfo(server.guid) else null
            val quota = dataSource.getSubscriptionItem(server.profile.subscriptionId)?.let { sub ->
                profileQuota(sub.totalBytes, sub.uploadBytes, sub.downloadBytes)
            }
            buildServerRowUiModel(
                server = server,
                subscriptionRemarks = subscriptionRemarks[server.profile.subscriptionId].orEmpty(),
                aetherProtocolLabel = aetherProtocolLabel,
            ).copy(
                speedText = currentSpeed?.text ?: savedSpeed?.speedText.orEmpty(),
                downloadMbps = (currentSpeed?.downloadMbps ?: savedSpeed?.downloadMbps).validDownloadSpeed(),
                subscriptionUsage = quota?.let {
                    dataSource.getString(R.string.fox_subscription_usage, it.usedGigabytes, it.remainingGigabytes)
                }.orEmpty(),
            )
        }
    }

    fun getSubscriptions(): List<SubscriptionCache> = dataSource.getSubscriptions()

    private fun resolveSelectedGroup(groups: List<GroupMapItem>): String {
        val current = uiState.value.selectedGroupId
        val resolved = when {
            groups.isEmpty() -> ""
            groups.any { it.id == current } -> current
            else -> groups.first().id
        }
        if (resolved != current) {
            dataSource.setSelectedSubscriptionId(resolved)
        }
        return resolved
    }

    private fun radialPreloadOrder(groups: List<GroupMapItem>, selectedIndex: Int): List<String> {
        if (groups.isEmpty()) return emptyList()
        val result = ArrayList<String>((groups.size - 1).coerceAtLeast(0))
        for (distance in 1 until groups.size) {
            val right = selectedIndex + distance
            val left = selectedIndex - distance
            if (right in groups.indices) result += groups[right].id
            if (left in groups.indices) result += groups[left].id
        }
        return result
    }

    fun setupGroupTab(forceRefresh: Boolean = false): Job {
        setupGroupJob?.cancel()
        preloadJob?.cancel()
        selectedGroupLoadJob?.cancel()

        return viewModelScope.launch(ioDispatcher) {
            try {
                if (forceRefresh) {
                    cacheMutex.withLock { groupDataCache.clear() }
                }
                val groups = dataSource.getSubscriptions().filterNot { it.subscription.hiddenFromTabs }.map {
                    GroupMapItem(id = it.guid, remarks = it.subscription.remarks)
                }
                val selectedGroup = resolveSelectedGroup(groups)
                val validIds = groups.mapTo(HashSet()) { it.id }
                groupUiFlows.keys.removeAll { it !in validIds }
                groupLoadMutexes.keys.removeAll { it !in validIds }

                _uiState.update {
                    it.copy(
                        groups = groups,
                        selectedGroupId = selectedGroup,
                        selectedGuid = dataSource.getSelectServer(),
                    )
                }
                groups.forEach { mutableServerGroupState(it.id) }

                if (groups.isEmpty()) {
                    cacheMutex.withLock { groupDataCache.clear() }
                    return@launch
                }

                val selectedServers = loadGroup(selectedGroup, forceRefresh)
                updateGroupUi(selectedGroup, selectedServers)

                if (!initialPageReady.isCompleted) {
                    initialPageReady.complete(Unit)
                }

                val selectedIndex =
                    groups.indexOfFirst { it.id == selectedGroup }.coerceAtLeast(0)
                val preloadOrder = radialPreloadOrder(groups, selectedIndex)
                preloadJob = viewModelScope.launch(preloadDispatcher) {
                    preloadOrder.forEach { groupId ->
                        ensureActive()
                        delay(32)
                        val servers = loadGroup(groupId, forceRefresh)
                        updateGroupUi(groupId, servers)
                    }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                LogUtil.e(AppConfig.TAG, "Failed to set up group tabs", error)
            } finally {
                if (!initialPageReady.isCompleted) {
                    initialPageReady.complete(Unit)
                }
            }
        }.also { setupGroupJob = it }
    }

    // ---------- Business actions (coroutine-based) ----------
    private fun importBatchConfig(configText: String) {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val (count, countSub) = dataSource.importBatchConfig(
                        configText, uiState.value.selectedGroupId, true
                    )
                    when {
                        count > 0 -> {
                            toast(dataSource.getString(R.string.title_import_config_count, count))
                            setupGroupTab(forceRefresh = true)
                        }

                        countSub > 0 -> setupGroupTab(forceRefresh = true)
                        else -> toastError(R.string.toast_failure)
                    }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Failed to import batch config", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    fun prepareAetherConnection(onReady: () -> Unit) {
        val guid = uiState.value.selectedGuid ?: return
        launchLoading {
            try {
                cancelAllPing()
                if (dataSource.decodeServerConfig(guid)?.configType == com.v2ray.ang.enums.EConfigType.AETHER && com.v2ray.ang.handler.MmkvManager.decodeSettingsBool(AppConfig.PREF_DICODE_AETHER_AUTO, false)) {
                    withContext(ioDispatcher) { com.v2ray.ang.core.AetherTransportDiscovery.prepare(getApplication<Application>(), guid) { progress -> viewModelScope.launch { toast(progress) } } }
                }
                onReady()
            } catch (cancelled: CancellationException) { throw cancelled }
            catch (error: Exception) { LogUtil.e(AppConfig.TAG, "Entry-hop discovery failed", error); toast(error.message.orEmpty()) }
        }
    }

    private fun rescanAether() {
        val guid = uiState.value.selectedGuid ?: return
        if (uiState.value.isRunning) { toast(R.string.acc_stop); return }
        launchLoading {
            try {
                cancelAllPing()
                val delay = withContext(ioDispatcher) { com.v2ray.ang.core.AetherTransportDiscovery.prepare(getApplication<Application>(), guid, true) { progress -> viewModelScope.launch { toast(progress) } } }
                toast("Aether · $delay ms")
                cacheMutex.withLock { groupDataCache.clear() }; setupGroupTab(forceRefresh = true)
            } catch (cancelled: CancellationException) { throw cancelled }
            catch (error: Exception) { LogUtil.e(AppConfig.TAG, "Entry-hop scan failed", error); toast(error.message.orEmpty()) }
        }
    }

    private fun discoverFinalMask() {
        val guid = uiState.value.selectedGuid ?: return
        launchLoading {
            try {
                cancelAllPing()
                val delay = withContext(ioDispatcher) {
                    com.v2ray.ang.core.FinalMaskDiscovery.discover(getApplication<Application>(), guid) { progress ->
                        viewModelScope.launch { toast(progress) }
                    }
                }
                toast("FinalMask · $delay ms")
                cacheMutex.withLock { groupDataCache.clear() }
                setupGroupTab(forceRefresh = true)
            } catch (cancelled: CancellationException) { throw cancelled }
            catch (error: Exception) { LogUtil.e(AppConfig.TAG, "FinalMask discovery failed", error); toast(error.message.orEmpty()) }
        }
    }

    private fun importConfigViaSub() {
        val subId = uiState.value.selectedGroupId
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val result = if (subId.isEmpty()) {
                        dataSource.updateConfigViaSubAll()
                    } else {
                        val item = dataSource.getSubscriptionItem(subId) ?: return@withContext
                        dataSource.updateConfigViaSub(SubscriptionCache(subId, item))
                    }
                    when {
                        result.successCount + result.failureCount + result.skipCount == 0 ->
                            toast(R.string.title_update_subscription_no_subscription)

                        result.successCount > 0 && result.failureCount + result.skipCount == 0 ->
                            toast(
                                getQuantityString(
                                    R.plurals.title_update_config_count,
                                    result.configCount,
                                    result.configCount,
                                )
                            )

                        else -> {
                            val summary = dataSource.getString(
                                R.string.title_update_subscription_result,
                                result.configCount, result.successCount, result.failureCount, result.skipCount
                            )
                            val hint = when {
                                result.certificateFailureCount > 0 -> dataSource.getString(R.string.subscription_certificate_failure)
                                result.tlsFailureCount > 0 -> dataSource.getString(R.string.subscription_tls_failure)
                                else -> ""
                            }
                            toast(if (hint.isEmpty()) summary else "$summary\n$hint")
                        }
                    }
                    if (result.configCount > 0) {
                        setupGroupTab(forceRefresh = true).join()
                        refreshSelectedGuid()
                        val primary = dataSource.getSubscriptions().firstOrNull { it.guid == AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID }
                        if (primary?.subscription?.enabled == true && dataSource.isDefaultAutoTestEnabled()
                            && (subId.isEmpty() || subId == primary.guid)) {
                            val prepared: SubscriptionCache = primary
                            dataSource.setSelectedSubscriptionId(prepared.guid)
                            _uiState.update { it.copy(selectedGroupId = prepared.guid) }
                            setupGroupTab(forceRefresh = true).join()
                            withContext(Dispatchers.Main) { testAllRealPing() }
                        }
                    }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Subscription update failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun exportAllAsync() {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val groupId = uiState.value.selectedGroupId
                    val list = if (groupId.isEmpty() && keywordFilter.isEmpty()) {
                        dataSource.getServerGuidList("")
                    } else {
                        currentServers().map { it.guid }
                    }
                    val ret = dataSource.shareNonCustomConfigsToClipboard(list)
                    if (ret > 0) {
                        toast(dataSource.getString(R.string.title_export_config_count, ret))
                    } else {
                        toastError(R.string.toast_failure)
                    }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Export failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun removeAllServerAsync() {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val count =
                        if (uiState.value.selectedGroupId.isEmpty() && keywordFilter.isEmpty()) {
                            dataSource.removeAllServer()
                        } else {
                            // PattNG: what the storage removed, a profile it refused to remove staying.
                            currentServers().count { dataSource.removeServer(it.guid) }
                        }
                    viewModelScope.launch(ioDispatcher) {
                        cacheMutex.withLock { groupDataCache.clear() }
                    }
                    setupGroupTab(forceRefresh = true)
                    toast(dataSource.getString(R.string.title_del_config_count, count))
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Delete all failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun removeDuplicateServerAsync() {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val seen = HashSet<ProfileItem>()
                    val duplicates = ArrayList<String>()
                    currentServers().forEach { server ->
                        val profile = server.profile
                        if (!profile.configType.isComplexType()) {
                            val identity = profile.duplicateIdentity()
                            if (!seen.add(identity)) duplicates += server.guid
                        }
                    }
                    // PattNG: what the storage removed, a profile it refused to remove staying.
                    val removed = duplicates.count { dataSource.removeServer(it) }
                    setupGroupTab(forceRefresh = true)
                    toast(dataSource.getString(R.string.title_del_duplicate_config_count, removed))
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Delete duplicate failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun removeInvalidServerAsync() {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    val count = removeInvalidServerInternal()
                    viewModelScope.launch(ioDispatcher) {
                        cacheMutex.withLock { groupDataCache.clear() }
                        setupGroupTab(forceRefresh = true)
                    }
                    toast(dataSource.getString(R.string.title_del_config_count, count))
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Delete invalid failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun removeInvalidServerInternal(): Int {
        val visibleServersOnly =
            uiState.value.selectedGroupId.isNotEmpty() || keywordFilter.isNotBlank()
        return if (visibleServersOnly) {
            currentServers().sumOf { server ->
                dataSource.removeInvalidServerByGuid(server.guid)
            }
        } else {
            dataSource.removeInvalidServersInGroup("")
        }
    }

    private fun sortByTestResultsAsync() {
        launchLoading {
            withContext(ioDispatcher) {
                try {
                    sortByTestResultsInternal()
                    cacheMutex.withLock { groupDataCache.clear() }
                    setupGroupTab(forceRefresh = true)
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "Sort by test results failed", e)
                    toastError(R.string.toast_failure)
                }
            }
        }
    }

    private fun sortByTestResultsInternal() {
        val subs = if (uiState.value.selectedGroupId.isEmpty()) {
            dataSource.getSubsList()
        } else {
            listOf(uiState.value.selectedGroupId)
        }
        subs.forEach { dataSource.sortByTestResultsForSub(it) }
    }

    fun subscriptionIdChanged(id: String) {
        if (_uiState.value.groups.none { it.id == id }) return
        mutableServerGroupState(id)
        if (uiState.value.selectedGroupId != id) {
            dataSource.setSelectedSubscriptionId(id)
            _uiState.update { it.copy(selectedGroupId = id) }
        }
        selectedGroupLoadJob?.cancel()
        selectedGroupLoadJob = viewModelScope.launch(ioDispatcher) {
            try {
                updateGroupUi(id, loadGroup(id))
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                LogUtil.e(AppConfig.TAG, "Failed to load selected group: $id", error)
            }
        }
    }

    fun reloadServerList() {
        val groupId = uiState.value.selectedGroupId
        selectedGroupLoadJob?.cancel()
        selectedGroupLoadJob = viewModelScope.launch(ioDispatcher) {
            updateGroupUi(groupId, loadGroup(groupId, forceRefresh = true))
        }
    }

    fun reloadAllGroups(groupIds: List<String>): Job {
        reloadJob?.cancel()
        return viewModelScope.launch(preloadDispatcher) {
            val selected = uiState.value.selectedGroupId
            val order = buildList {
                if (selected in groupIds) add(selected)
                addAll(groupIds.filter { it != selected })
            }
            order.forEachIndexed { index, groupId ->
                ensureActive()
                if (index > 0) delay(32)
                updateGroupUi(groupId, loadGroup(groupId, forceRefresh = true))
            }
        }.also { reloadJob = it }
    }

    fun filterConfig(keyword: String) {
        if (keyword == keywordFilter) return
        keywordFilter = keyword
        filterJob?.cancel()
        filterJob = viewModelScope.launch(defaultDispatcher) {
            delay(300)
            // PattNG: with how many of each group's moves were settled when it was cached, and the number of the reading it
            // is, see [updateGroupUi].
            val snapshot = cacheMutex.withLock {
                groupDataCache.mapValues { (groupId, servers) ->
                    GroupReading(servers, settledMoves.getOrDefault(groupId, 0), readingNumbers.getOrDefault(groupId, 0))
                }
            }
            ensureActive()
            snapshot.forEach { (groupId, reading) ->
                ensureActive()
                updateGroupUi(groupId, reading)
            }
        }
    }

    fun updateSelectedGuid(guid: String) {
        dataSource.setSelectServer(guid)
        _uiState.update { it.copy(selectedGuid = guid) }
    }

    fun refreshSelectedGuid() {
        _uiState.update { it.copy(selectedGuid = dataSource.getSelectServer()) }
    }

    fun removeServerAndRefresh(guid: String) {
        if (guid == uiState.value.selectedGuid) {
            toast(R.string.toast_action_not_allowed)
            return
        }
        viewModelScope.launch(ioDispatcher) {
            // PattNG: a removal the storage refused is told; the list, shown anew, keeps the profile.
            if (!dataSource.removeServer(guid)) toastError(R.string.toast_failure)
            cacheMutex.withLock { groupDataCache.clear() }
            setupGroupTab(forceRefresh = true).join()
        }
    }

    /**
     * Shows the profile [fromGuid] names where the one [toGuid] names stands, and stores it there; the job storing it,
     * null when nothing moved. PattNG: by the two guids, see [storeMove], even when the screen closes right after. A
     * move the storage refused is told, see [MainUiState.moveRefusal], once, when the group's last move asked for is
     * stored, and the groups are shown anew, as stored, so that the reading comes after every move queued behind the
     * refused one. Not in the list of every group, [groupId] empty, which is no stored list.
     */
    fun moveServer(groupId: String, fromGuid: String, toGuid: String): Job? {
        if (groupId.isEmpty()) return null
        synchronized(groupShowLock) {
            val groupState = mutableServerGroupState(groupId).value
            val servers = groupState.servers.toMutableList()
            val fromPosition = servers.indexOfFirst { it.guid == fromGuid }
            val toPosition = servers.indexOfFirst { it.guid == toGuid }
            if (!servers.moveItem(fromPosition, toPosition)) return null
            val rows = groupState.rows.toMutableList()
            rows.moveItem(fromPosition, toPosition)
            mutableServerGroupState(groupId).value = ServerGroupUiState(servers, rows)
            shownMoves.merge(groupId, 1, Int::plus)
            unstoredMoves.merge(groupId, 1, Int::plus)
        }
        // A drag emits several moves; each is stored once the one before it is, in the order they were made.
        val previousPersistenceJob = serverOrderPersistenceJobs[groupId]
        // PattNG: begun at once, on the main thread the move comes on, and the store kept from cancellation, so that a
        // screen closing right after neither stops it nor keeps it from starting.
        return viewModelScope.launch {
            val moved = withContext(NonCancellable + ioDispatcher) {
                previousPersistenceJob?.join()
                storeMove(groupId, fromGuid, toGuid)
            }
            if (!moved) refusedMoveGroups += groupId
            // PattNG: once the group's last move asked for is settled: a refusal among them told, and the groups read anew;
            // or else a reading held back for them taken anew, see [updateGroupUi].
            val (refused, readEarly) = synchronized(groupShowLock) {
                if (unstoredMoves.merge(groupId, -1, Int::plus) != 0) {
                    false to false
                } else {
                    refusedMoveGroups.remove(groupId) to groupsReadEarly.remove(groupId)
                }
            }
            if (refused) {
                val refusal = moveRefusals.incrementAndGet()
                _uiState.update { it.copy(moveRefusal = refusal) }
                setupGroupTab(forceRefresh = true)
            } else if (readEarly) {
                showGroupAnew(groupId)
            }
        }.also { serverOrderPersistenceJobs[groupId] = it }
    }

    /**
     * PattNG: stores the move of the profile [fromGuid] names to where the one [toGuid] names stands, in the list of
     * [groupId] as stored then, see [MainDataSource.moveServer], so that a profile an update stored, or a removal took
     * away, meanwhile is not undone, and makes it in the group's cached list too, under the group's load lock, see
     * [loadGroup]: a reading of the group comes before the move is stored or after it is cached, so the cached list stays
     * the stored one; and counts it settled, see [settledMoves]. Whether the storage took it.
     */
    private suspend fun storeMove(groupId: String, fromGuid: String, toGuid: String): Boolean =
        groupLoadMutexes.computeIfAbsent(groupId) { Mutex() }.withLock {
            val moved = dataSource.moveServer(groupId, fromGuid, toGuid)
            cacheMutex.withLock {
                if (moved) {
                    groupDataCache[groupId]?.toMutableList()?.let { cached ->
                        if (cached.moveItem(cached.indexOfFirst { it.guid == fromGuid }, cached.indexOfFirst { it.guid == toGuid })) {
                            groupDataCache[groupId] = cached
                        }
                    }
                }
                // PattNG: settled, stored or refused: a reading from now on has it as stored, see [updateGroupUi].
                settledMoves.merge(groupId, 1, Int::plus)
            }
            moved
        }

    // ---------- Testing ----------
    private fun testConnectionSpeed() {
        if (!uiState.value.isRunning || speedTestJob?.isActive == true) return
        cancelAllPing()
        val guid = uiState.value.selectedGuid
        _uiState.update { it.copy(isTesting = true) }
        speedTestJob = viewModelScope.launch {
            try {
                val result = com.v2ray.ang.core.ProxyThroughputProbe.measure(if (!com.v2ray.ang.handler.SettingsManager.getSocksUsername().isNullOrBlank()) com.v2ray.ang.handler.SettingsManager.getHttpPort() else com.v2ray.ang.handler.SettingsManager.getSocksPort(),
                    com.v2ray.ang.handler.SettingsManager.getSocksUsername(), com.v2ray.ang.handler.SettingsManager.getSocksPassword())
                if (uiState.value.isRunning && uiState.value.selectedGuid == guid && guid != null) {
                    val downloadMbps = result.downloadMbps.validDownloadSpeed()
                    val text = dataSource.getString(R.string.connection_speed_result,
                        downloadMbps?.let { String.format(java.util.Locale.ROOT, "%.2f", it) } ?: "—",
                        result.uploadMbps?.let { String.format(java.util.Locale.ROOT, "%.2f", it) } ?: "—")
                    speedResults[guid] = ProfileSpeed(text, downloadMbps)
                    com.v2ray.ang.handler.MmkvManager.encodeServerSpeed(guid, text, downloadMbps)
                    groupUiFlows.values.forEach { flow -> flow.update { state -> state.copy(rows = state.rows.map { row ->
                        if (row.guid == guid) row.copy(speedText = text, downloadMbps = downloadMbps) else row
                    }) } }
                }
            } finally { _uiState.update { it.copy(isTesting = testRequests.isTesting) } }
        }
    }

    fun cancelAllPing() {
        automaticConnectionCheckJob?.cancel()
        smartSession = null
        smartDeadline?.cancel()
        smartDeadline = null
        _uiState.update { it.copy(isSmartConnecting = false, startupConnectGuid = null) }
        speedTestJob?.cancel()
        speedTestJob = null
        bulkTestJob?.cancel()
        bulkTestJob = null
        testRequests.bulk?.let { request ->
            cancelledBulkGroups[request.id] = request.groupId
            // A worker might never start, so do not retain an unbounded history of cancelled IDs.
            if (cancelledBulkGroups.size > 64) cancelledBulkGroups.remove(cancelledBulkGroups.keys.first())
        }
        testRequests.cancelBulk()
        diagnosticMode = null
        testRequests.invalidateCurrent()
        cancelPendingTestResults()
        resetTestStatus()
        dataSource.cancelAllPing()
    }

    private fun resetTestStatus() {
        _uiState.update {
            it.copy(
                isTesting = testRequests.isTesting,
                status = if (testRequests.isTesting) MainStatus.Testing
                else if (it.isRunning) MainStatus.Connected else MainStatus.Disconnected
            )
        }
    }

    fun testAllRealPing(onlyTcp: Boolean = false, maxServers: Int = Int.MAX_VALUE, startupGuids: List<String>? = null, smartQuick: Boolean? = null) {
        cancelAllPing()
        diagnosticMode = null
        val groupId = uiState.value.selectedGroupId
        val servers = currentServers()
        if (servers.isEmpty()) {
            return
        }
        val serverGuids = startupGuids?.take(90) ?: servers.take(maxServers).map { it.guid }
        if (maxServers < Int.MAX_VALUE) startupTestTargets = startupTestTargets + serverGuids
        freshTestResults.clear()
        bulkReadGeneration.incrementAndGet()
        val request = testRequests.beginBulk(groupId)
        if (smartQuick != null) {
            smartSession = SmartSession(request.id, dataSource.connectionRequestVersion(), smartQuick)
            _uiState.update { it.copy(isSmartConnecting = true) }
            smartDeadline = viewModelScope.launch { delay(70_000L); finishSmartConnect(request.id) }
        }
        val message = TestServiceMessage(
            key = AppConfig.MSG_MEASURE_CONFIG_START,
            subscriptionId = groupId,
            serverGuids = if (keywordFilter.isNotEmpty() || maxServers < Int.MAX_VALUE) serverGuids else emptyList(),
            onlyTcp = onlyTcp
        )
        _uiState.update {
            it.copy(
                isTesting = true,
                status = MainStatus.Testing
            )
        }
        bulkTestJob = viewModelScope.launch {
            dataSource.sendMsg2TestService(message, request.id)
        }
    }

    /** The worker saves metadata before its terminal signal. Show those stored results, not
     * queued/cancelled events, and do not disrupt a newer active test or connection request. */
    private fun refreshCancelledResults(groupId: String) {
        if (testRequests.bulk != null) return // newer test's terminal refresh will reconcile storage
        val generation = bulkReadGeneration.get()
        val selected = uiState.value.selectedGroupId
        val ids = uiState.value.groups.map { it.id }.filter { groupId.isEmpty() || it == groupId || it.isEmpty() }
        val ordered = ids.sortedBy { if (it == selected) 0 else 1 }
        viewModelScope.launch(ioDispatcher) {
            for (id in ordered) {
                if (generation != bulkReadGeneration.get()) return@launch
                val reading = loadGroup(id)
                if (generation != bulkReadGeneration.get()) return@launch
                updateGroupUi(id, reading)
            }
        }
    }

    private fun cancelPendingTestResults() {
        testResultFlushJob?.cancel()
        testResultFlushJob = null
        pendingTestResults.clear()
    }

    private fun scheduleAutomaticConnectionCheck(version: String, generation: String) {
        automaticConnectionCheckJob?.cancel()
        automaticConnectionCheckJob = viewModelScope.launch {
            // The daemon supplies a ready token only for the eligible session and
            // independently checks again before network I/O. The UI never infers
            // authorization from the global settings of a distinct saved route.
            delay(300)
            val state = uiState.value
            if (!state.isRunning || state.status is MainStatus.Connecting || testRequests.isTesting ||
                speedTestJob?.isActive == true || !dataSource.isConnectionRequestCurrent(version)) return@launch
            runCurrentServerRealPing(AutomaticConnectionCheck.requestId(version, generation))
        }
    }

    fun testCurrentServerRealPing() {
        automaticConnectionCheckJob?.cancel()
        runCurrentServerRealPing()
    }

    private fun runCurrentServerRealPing(automaticRequestId: String? = null) {
        if (!uiState.value.isRunning) return
        speedTestJob?.cancel()
        speedTestJob = null
        val requestId = automaticRequestId?.let { testRequests.beginCurrent(it) } ?: testRequests.beginCurrent()
        _uiState.update { it.copy(isTesting = true, status = MainStatus.Testing) }
        dataSource.testCurrentServerRealPing(requestId)
    }

    private fun onTestsFinished(requestId: String) {
        if (smartSession?.requestId == requestId) {
            viewModelScope.launch { finishSmartConnect(requestId) }
            return
        }
        val request = testRequests.completeBulk(requestId) ?: return
        val wasDiagnostic = diagnosticMode != null
        diagnosticMode = null
        resetTestStatus()
        viewModelScope.launch {
            withContext(ioDispatcher) {
                if (!wasDiagnostic) dataSource.sortByTestResultsForSub(request.groupId)
                cacheMutex.withLock { groupDataCache.clear() }
                reloadAllGroups(_uiState.value.groups.map { it.id }).join()
            }
            if (!wasDiagnostic && startupLocationGroup == request.groupId) {
                startupLocationGroup = null
                preparationDone?.complete(Unit)
            } else if (wasDiagnostic && uiState.value.preparationVisible) {
                preparationDone?.complete(Unit)
            }
        }
    }

    fun testAllLocations(groupId: String = uiState.value.selectedGroupId) = runDiagnostic(groupId, false)
    private fun testAllSanctions() = runDiagnostic(uiState.value.selectedGroupId, true)
    private fun runDiagnostic(groupId: String, sanctions: Boolean) {
        cancelAllPing()
        val preparationTargets = if (_uiState.value.preparationVisible && !sanctions)
            mutableServerGroupState(groupId).value.servers.filter { it.testDelayMillis > 0 }.map { it.guid }
        else emptyList()
        if (_uiState.value.preparationVisible && !sanctions && preparationTargets.isEmpty()) {
            preparationDone?.complete(Unit)
            return
        }
        bulkReadGeneration.incrementAndGet()
        val request = testRequests.beginBulk(groupId)
        diagnosticMode = if (sanctions) "sanctions" else "location"
        _uiState.update { it.copy(isTesting = true, status = MainStatus.Testing) }
        dataSource.sendMsg2TestService(TestServiceMessage(key = AppConfig.MSG_MEASURE_CONFIG_START,
            subscriptionId = groupId, serverGuids = preparationTargets, locationOnly = !sanctions, sanctionsOnly = sanctions), request.id)
    }
    private fun testAllSecurity() {
        viewModelScope.launch(ioDispatcher) {
            val groupId = uiState.value.selectedGroupId
            val state = serverGroupState(groupId).value
            val servers = state.servers.map { server -> server.copy(securityInfo = when {
                server.profile.insecure == true -> dataSource.getString(R.string.security_risky)
                !server.profile.security.isNullOrBlank() -> dataSource.getString(R.string.security_safe)
                else -> dataSource.getString(R.string.security_medium)
            }) }
            mutableServerGroupState(groupId).value = ServerGroupUiState(servers, buildServerRows(groupId, servers))
        }
    }

    fun triggerLocateSelectedServer() {
        val selected = dataSource.getSelectServer() ?: return
        val profile = dataSource.decodeServerConfig(selected) ?: return
        val groupId = profile.subscriptionId
        if (_uiState.value.groups.none { it.id == groupId }) return
        viewModelScope.launch(ioDispatcher) {
            updateGroupUi(groupId, loadGroup(groupId))
            if (_uiState.value.selectedGroupId != groupId) {
                dataSource.setSelectedSubscriptionId(groupId)
            }
            val target = LocateTarget(groupId, selected)
            _uiState.update {
                it.copy(selectedGroupId = groupId, locateTarget = target)
            }
        }
    }

    private fun consumeLocateTarget() {
        _uiState.update { it.copy(locateTarget = null) }
    }

    // ---------- Running state ----------
    private fun updateRunningState(running: Boolean, clearTestingText: Boolean = true) {
        if (!running) {
            automaticConnectionCheckJob?.cancel()
            speedTestJob?.cancel()
            speedTestJob = null
        }
        if (!running || clearTestingText) testRequests.invalidateCurrent()
        _uiState.update { state ->
            state.copy(
                isRunning = running,
                isTesting = testRequests.isTesting,
                status = runningStatus(state.status, state.isRunning, running, clearTestingText)
            )
        }
    }

    override fun onCleared() {
        startupJob?.cancel()
        setupGroupJob?.cancel()
        preloadJob?.cancel()
        selectedGroupLoadJob?.cancel()
        reloadJob?.cancel()
        filterJob?.cancel()
        cancelAllPing()
        dataSource.close()
        super.onCleared()
    }

    /** PattNG: what becomes of a reading of a group, see [readingFate]. */
    internal enum class ReadingFate { SHOW, OVERTAKEN, HOLD_UNTIL_SETTLED, READ_AGAIN }

    companion object {
        private const val TEST_RESULT_FLUSH_INTERVAL_MS = 500L

        /**
         * PattNG: what becomes of a reading of a group numbered [number] when the one shown last is [lastShown], taken
         * when [settledWhenRead] of the group's moves were settled, now that [shownMoves] were shown and [unsettledMoves]
         * of them are not settled yet, and filtered as the search stands now or not, [filteredAsSearched]: one older than
         * the one shown is not shown over it; one that a move shown since it was taken overtook waits until the group's
         * moves are settled, or, when they are by now, is taken anew, as one filtered for a search changed since is;
         * else it is shown.
         */
        internal fun readingFate(
            number: Int,
            lastShown: Int,
            settledWhenRead: Int,
            shownMoves: Int,
            unsettledMoves: Int,
            filteredAsSearched: Boolean,
        ): ReadingFate =
            when {
                number < lastShown -> ReadingFate.OVERTAKEN
                settledWhenRead < shownMoves && unsettledMoves > 0 -> ReadingFate.HOLD_UNTIL_SETTLED
                settledWhenRead < shownMoves || !filteredAsSearched -> ReadingFate.READ_AGAIN
                else -> ReadingFate.SHOW
            }

        /**
         * The status after a running or stopped signal. A test text survives a repeated signal
         * that changes nothing, but a connecting status does not: the daemon repeats the
         * connecting signal right after a running one whenever the tunnel is still on its way.
         */
        internal fun runningStatus(
            current: MainStatus,
            wasRunning: Boolean,
            running: Boolean,
            clearTestingText: Boolean,
        ): MainStatus =
            if (!clearTestingText && wasRunning == running && current !is MainStatus.Connecting) current
            else if (running) MainStatus.Connected else MainStatus.Disconnected
    }

    // ---------- Factory ----------
    class Factory(private val application: Application, private val dataSource: MainDataSource) : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <T : ViewModel> create(modelClass: Class<T>): T {
            if (modelClass.isAssignableFrom(MainViewModel::class.java)) {
                return MainViewModel(application, dataSource) as T
            }
            throw IllegalArgumentException("Unknown ViewModel class")
        }
    }
}

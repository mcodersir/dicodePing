namespace ServiceLib.Services;

public class ProcessService : IDisposable
{
    private readonly Process _process;
    private readonly bool _privateProtocol;
    private readonly Func<bool, string, Task>? _updateFunc;
    private bool _isDisposed;
    private readonly Queue<string> _recentOutput = new();
    private readonly object _outputLock = new();

    private FoxAutomaticWindowsWarpOwner? _automaticWarpOwner;
    private int _startupCompleted;
    public bool StartupCompleted => Volatile.Read(ref _startupCompleted) == 1;
    public int Id => _process.Id;
    public IntPtr Handle => _process.Handle;
    public bool HasExited => _process.HasExited;
    public string? TemporaryConfigPath { get; set; }
    public bool StopRequested { get; private set; }
    private volatile string? _foxEntryRoute;
    public string? FoxEntryRoute => _foxEntryRoute;

    internal void ConfirmFoxReadyRoute(JsonObject validated)
    {
        if (_automaticWarpOwner is null || StopRequested || HasExited) return;
        var route = FoxAutomaticWindowsWarpOwner.ReadString(validated, "entry_route");
        if (route is "fox-direct" or "fox-via-warp") _foxEntryRoute = route;
    }
    public event Action<int>? Exited;

    /// <summary>Last captured output lines (oldest first) for failure diagnostics.</summary>
    public string RecentOutput
    {
        get
        {
            lock (_outputLock)
            {
                return string.Join(Environment.NewLine, _recentOutput);
            }
        }
    }

    public ProcessService(
        string fileName,
        string arguments,
        string workingDirectory,
        bool displayLog,
        bool redirectInput,
        Dictionary<string, string>? environmentVars,
        Func<bool, string, Task>? updateFunc, bool privateProtocol = false, bool privateDiagnosticOutput = false)
    {
        _updateFunc = updateFunc;
        _privateProtocol = privateProtocol;

        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = redirectInput,
                RedirectStandardOutput = displayLog || privateProtocol,
                RedirectStandardError = displayLog || privateProtocol,
                CreateNoWindow = true,
                StandardOutputEncoding = displayLog || privateProtocol ? Encoding.UTF8 : null,
                StandardErrorEncoding = displayLog || privateProtocol ? Encoding.UTF8 : null,
            },
            EnableRaisingEvents = true
        };

        if (environmentVars != null)
        {
            foreach (var kv in environmentVars)
            {
                _process.StartInfo.Environment[kv.Key] = kv.Value;
            }
        }

        _process.Exited += (_, _) =>
        {
            var exitCode = -1;
            try { exitCode = _process.ExitCode; } catch { }
            _ = CloseWarpOwnerAsync();
            Exited?.Invoke(exitCode);
        };

        if (displayLog && !privateProtocol)
        {
            RegisterEventHandlers(privateDiagnosticOutput);
        }
    }

    public async Task StartAsync(string pwd = null)
    {
        _process.Start();

        if (_process.StartInfo.RedirectStandardOutput)
        {
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        if (_process.StartInfo.RedirectStandardInput)
        {
            await Task.Delay(10);
            await _process.StandardInput.WriteLineAsync(pwd);
        }
    }

    public Task<JsonObject> StartPrivateProtocolAsync(JsonObject request, Func<JsonObject, Task>? onEvent, CancellationToken token)
        => StartPrivateProtocolAsync(request, onEvent, token, automaticWarpOwner: null);

    internal async Task<JsonObject> StartPrivateProtocolAsync(JsonObject request, Func<JsonObject, Task>? onEvent,
        CancellationToken token, FoxAutomaticWindowsWarpOwner? automaticWarpOwner)
    {
        if (!_privateProtocol) throw new InvalidOperationException("Not a private helper process");
        if (automaticWarpOwner is not null)
        {
            if (FoxAutomaticWindowsWarpOwner.ReadString(request, "operation") != "serve" ||
                Interlocked.CompareExchange(ref _automaticWarpOwner, automaticWarpOwner, null) is not null)
                throw new InvalidOperationException("Fox WARP requires a dedicated serve request");
            request["automatic_warp"] = true;
        }
        try
        {
            return await RunPrivateProtocolAsync(request, onEvent, token, automaticWarpOwner);
        }
        catch
        {
            await CloseWarpOwnerAsync();
            throw;
        }
    }

    private async Task<JsonObject> RunPrivateProtocolAsync(JsonObject request, Func<JsonObject, Task>? onEvent,
        CancellationToken token, FoxAutomaticWindowsWarpOwner? automaticWarpOwner)
    {
        _process.Start();
        request["config_cache"] = Path.Combine(FoxAccounts.Folder, "foxy_config.json");
        Directory.CreateDirectory(FoxAccounts.Folder);
        await _process.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), token);
        await _process.StandardInput.FlushAsync(token);
        // Never forward protocol output to UI logs: it carries account tokens.
        _ = Task.Run(async () => { try { while (await _process.StandardError.ReadLineAsync() is { }) { } } catch (Exception) { /* Owned private pipe closed. */ } });
        bool handoffSeen = false, handoffReady = false;
        JsonObject result;
        while (true)
        {
            var line = await _process.StandardOutput.ReadLineAsync(token);
            result = JsonNode.Parse(line ?? "{}") as JsonObject ?? new JsonObject();
            if (FoxAutomaticWindowsWarpOwner.ReadString(result, "event") != FoxAutomaticWindowsWarpOwner.EventName) break;
            if (automaticWarpOwner is null || handoffSeen || StopRequested)
                throw new FoxException("helper", "Unexpected Fox provider handoff");
            handoffSeen = true;
            var reply = await automaticWarpOwner.PrepareAsync(result, _process, token);
            token.ThrowIfCancellationRequested();
            if (StopRequested || _process.HasExited) throw new FoxException("helper", "Fox start cancelled");
            handoffReady = reply["ready"]?.GetValue<bool>() == true;
            await _process.StandardInput.WriteLineAsync(reply.ToJsonString().AsMemory(), token);
            await _process.StandardInput.FlushAsync(token);
        }
        if (result["ok"]?.GetValue<bool>() != true)
            throw new FoxException(result["error"]?.ToString() ?? "helper", result["message"]?.ToString() ?? "Fox helper did not start");
        if (automaticWarpOwner is not null &&
            ((handoffSeen && !handoffReady) || FoxAutomaticWindowsWarpOwner.ReadString(result, "entry_route") !=
                (handoffReady ? "fox-via-warp" : "fox-direct")))
            throw new FoxException("helper", "Invalid Fox connection route");
        if (onEvent is not null) _ = Task.Run(async () => {
            try {
                await DrainFoxSessionEventsAsync(_process.StandardOutput, onEvent,
                    allowMalformedLegacyLine: automaticWarpOwner is null);
            } catch (Exception) { /* Stopping an owned helper closes the private pipe. */ }
        });
        return result;
    }

    private static async Task DrainFoxSessionEventsAsync(TextReader output, Func<JsonObject, Task> onEvent,
        bool allowMalformedLegacyLine)
    {
        while (await output.ReadLineAsync() is { } line)
        {
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(line); }
            catch (System.Text.Json.JsonException) when (allowMalformedLegacyLine) { continue; }
            if (parsed is not JsonObject message) continue;

            var kind = FoxAutomaticWindowsWarpOwner.ReadString(message, "event");
            if (kind is not ("state" or "quota"))
            {
                await onEvent(message);
                continue;
            }
            if (message[kind == "state" ? "state" : "account"] is not JsonObject) continue;

            try { await onEvent(message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException
                || ex is FoxException { Code: "vault_unreadable" })
            {
                // A failed post-ready vault update must not abandon the helper's pipe.
                // Neither the line nor the exception may be logged: both can contain private data.
            }
        }
    }

    private async Task CloseWarpOwnerAsync()
    {
        _foxEntryRoute = null;
        var owner = Interlocked.Exchange(ref _automaticWarpOwner, null);
        if (owner is not null)
        {
            try { await owner.DisposeAsync(); }
            catch (Exception) { /* Never log private provider state. */ }
        }
    }

    public async Task WaitForStartupAsync(TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        while (!StartupCompleted && !HasExited) {
            try { await Task.Delay(50, deadline.Token); }
            catch (OperationCanceledException) { throw new TimeoutException("TUN/core startup timed out. " + RecentOutput); }
        }
        if (HasExited) throw new IOException("TUN/core startup failed. " + RecentOutput);
    }
    public async Task StopAsync()
    {
        StopRequested = true;
        await CloseWarpOwnerAsync();
        if (_privateProtocol) { try { _process.StandardInput.Close(); } catch { } }
        try { if (_process.HasExited) return; }
        catch (InvalidOperationException) { return; }

        try
        {
            if (_process.StartInfo.RedirectStandardOutput)
            {
                try
                {
                    _process.CancelOutputRead();
                }
                catch { }
                try
                {
                    _process.CancelErrorRead();
                }
                catch { }
            }

            try
            {
                if (Utils.IsNonWindows())
                {
                    _process.Kill(true);
                }
            }
            catch { }

            try
            {
                _process.Kill();
            }
            catch { }
            try
            {
                using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _process.WaitForExitAsync(exitTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                await (_updateFunc?.Invoke(false, "Core shutdown timed out; cleaning stale resources before restart.") ?? Task.CompletedTask);
            }
        }
        catch (Exception ex)
        {
            await (_updateFunc?.Invoke(true, ex.Message) ?? Task.CompletedTask);
        }
    }

    private void RegisterEventHandlers(bool privateDiagnosticOutput)
    {
        void dataHandler(object sender, DataReceivedEventArgs e)
        {
            if (e.Data.IsNotEmpty())
            {
                if (e.Data.Contains("sing-box started", StringComparison.OrdinalIgnoreCase) ||
                    (e.Data.Contains("core: Xray", StringComparison.OrdinalIgnoreCase) && e.Data.Contains(" started", StringComparison.OrdinalIgnoreCase))) Interlocked.Exchange(ref _startupCompleted, 1);
                if (privateDiagnosticOutput) return;
                lock (_outputLock)
                {
                    _recentOutput.Enqueue(e.Data);
                    while (_recentOutput.Count > 20)
                    {
                        _recentOutput.Dequeue();
                    }
                }
                // Persist every core line: the gui log is what "لطفاً گزارش را ببینید"
                // points at, so it must contain the core's own diagnostics too.
                Logging.SaveLog("Core: " + e.Data);
                _ = _updateFunc?.Invoke(false, e.Data + Environment.NewLine);
            }
        }

        _process.OutputDataReceived += dataHandler;
        _process.ErrorDataReceived += dataHandler;

        _process.Exited += (s, e) =>
        {
            try
            {
                _process.OutputDataReceived -= dataHandler;
                _process.ErrorDataReceived -= dataHandler;
            }
            catch
            {
            }
        };
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _ = CloseWarpOwnerAsync();
        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    _process.CancelOutputRead();
                }
                catch { }
                try
                {
                    _process.CancelErrorRead();
                }
                catch { }

                _process.Kill();
            }

            _process.Dispose();
        }
        catch (Exception ex)
        {
            _updateFunc?.Invoke(true, ex.Message);
        }

        if (TemporaryConfigPath is not null)
        {
            try { File.Delete(TemporaryConfigPath); } catch (Exception ex) { Logging.SaveLog("Temporary probe cleanup", ex); }
        }
        _isDisposed = true;
        GC.SuppressFinalize(this);
    }
}

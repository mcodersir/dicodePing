using NLog;
using NLog.Config;
using NLog.Targets;

namespace ServiceLib.Common;

public class Logging
{
    private static readonly Logger _logger1 = LogManager.GetLogger("Log1");
    private static readonly Logger _logger2 = LogManager.GetLogger("Log2");
    private static readonly object _sessionHistoryLock = new();
    private static readonly Queue<string> _sessionHistory = new();
    private const int MaxSessionHistoryLines = 1024;

    private static readonly AsyncLocal<int> QuietPreparationDepth = new();
    internal static bool IsQuietPreparation => QuietPreparationDepth.Value != 0;

    // Only the calling asynchronous preparation flow is quiet. Do not use
    // this for runtime startup, child-process diagnostics, or process-wide UI.
    internal static IDisposable BeginQuietPreparation() => new QuietPreparation();

    private sealed class QuietPreparation : IDisposable
    {
        private readonly int _previous = QuietPreparationDepth.Value;
        private bool _disposed;

        public QuietPreparation() => QuietPreparationDepth.Value = _previous + 1;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            QuietPreparationDepth.Value = _previous;
        }
    }

    public static void Setup()
    {
        LoggingConfiguration config = new();
        FileTarget fileTarget = new()
        {
            Name = "file",
            Layout = "${longdate}-${level:uppercase=true} ${message}",
            FileName = Utils.GetLogPath("${shortdate}.txt"),
            ArchiveFileName = Utils.GetLogPath("archives/${shortdate}.{#}.txt"),
            ArchiveAboveSize = 5 * 1024 * 1024,
            ArchiveEvery = FileArchivePeriod.Day,
            MaxArchiveFiles = 30,
            KeepFileOpen = true,
        };
        var asyncTarget = new NLog.Targets.Wrappers.AsyncTargetWrapper(
            fileTarget,
            8192,
            NLog.Targets.Wrappers.AsyncTargetWrapperOverflowAction.Discard)
        {
            Name = "asyncFile",
            BatchSize = 256,
            TimeToSleepBetweenBatches = 25,
        };
        config.AddTarget("file", fileTarget);
        config.AddTarget("asyncFile", asyncTarget);
        config.LoggingRules.Add(new LoggingRule("*", LogLevel.Debug, LogLevel.Fatal, asyncTarget));
        LogManager.Configuration = config;
    }

    public static void Flush(int timeoutMs = 1500)
    {
        try
        {
            LogManager.Flush(TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 100, 10000)));
        }
        catch
        {
            // Flushing on export/shutdown is best-effort.
        }
    }

    public static void LoggingEnabled(bool enable)
    {
        if (!enable) LogManager.SuspendLogging();
        else LogManager.ResumeLogging();
    }

    public static void SaveLog(string strContent)
    {
        if (IsQuietPreparation || !LogManager.IsLoggingEnabled())
        {
            return;
        }

        strContent = ServiceLib.Services.DiagnosticArchive.Redact(strContent ?? string.Empty);
        // Persist fixed category only so unrecognized credentials/contexts never touch disk logs.
        // Full redacted details stay available in the live active session viewer.
        _logger1.Info("Application activity. Redacted details are available in the active session.");
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-INFO {strContent}";
        RecordSessionLine(line);
        AppEvents.SendMsgViewRequested.Publish(line);
    }

    // Native core stdout/stderr is published exactly once. Preserve native severity, but
    // a failed process-name lookup is recoverable: Xray continues matching other rules.
    // Never persist raw endpoint/process/credential details to disk.
    internal static void SaveCoreLog(string category, string content)
    {
        if (IsQuietPreparation || !LogManager.IsLoggingEnabled()) return;
        var level = CoreLogLevel(content);
        var safeContent = ServiceLib.Services.DiagnosticArchive.Redact(content);
        _logger1.Log(level, "Core diagnostic. Redacted details are available in the active session.");
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-{level.Name.ToUpperInvariant()} {category}: {safeContent}";
        RecordSessionLine(line);
        AppEvents.SendMsgViewRequested.Publish(line);
    }

    internal static LogLevel CoreLogLevel(string line)
    {
        // Xray places [Severity] directly after its native timestamp. Do not infer the
        // severity from arbitrary URLs, remote error text or a user's own profile name.
        var header = System.Text.RegularExpressions.Regex.Match(line,
            @"^\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2}(?:\.\d+)? \[(Debug|Info|Warning|Error)\] ");
        if (!header.Success) return LogLevel.Info;
        return header.Groups[1].Value switch
        {
            "Debug" => LogLevel.Debug,
            "Warning" => LogLevel.Warn,
            "Error" when line.AsSpan(header.Length).SequenceEqual("app/router: Unables to find local process name: common/net: not found") => LogLevel.Warn,
            "Error" => LogLevel.Error,
            _ => LogLevel.Info,
        };
    }

    public static void SaveLog(string strTitle, Exception ex)
    {
        if (IsQuietPreparation || !LogManager.IsLoggingEnabled())
        {
            return;
        }

        strTitle = ServiceLib.Services.DiagnosticArchive.Redact(strTitle ?? string.Empty);
        // Persist fixed categories only; keep redacted exception context in the live session viewer.
        switch (ex)
        {
            case EntryHopService.UsqueRegistrationException: _logger2.Error("WARP identity registration failed. See active session for the safe failure stage."); break;
            case OperationCanceledException: _logger2.Error("An operation was cancelled."); break;
            case TimeoutException: _logger2.Error("An operation timed out."); break;
            case System.Net.Http.HttpRequestException: _logger2.Error("An HTTP request failed."); break;
            case UnauthorizedAccessException: _logger2.Error("An operation was denied by local permissions."); break;
            case IOException: _logger2.Error("An input/output operation failed."); break;
            case System.Text.Json.JsonException: _logger2.Error("Structured data could not be read."); break;
            default: _logger2.Error("An application operation failed."); break;
        }
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-ERROR {strTitle}: {FormatRedactedException(ex)}";
        RecordSessionLine(line);
        AppEvents.SendMsgViewRequested.Publish(line);
    }

    private static void RecordSessionLine(string line)
    {
        lock (_sessionHistoryLock)
        {
            while (_sessionHistory.Count >= MaxSessionHistoryLines)
                _sessionHistory.Dequeue();
            _sessionHistory.Enqueue(line);
        }
    }

    internal static string GetSessionHistorySnapshot()
    {
        lock (_sessionHistoryLock)
        {
            return _sessionHistory.Count == 0 ? string.Empty : string.Join(Environment.NewLine, _sessionHistory);
        }
    }

    private static string FormatRedactedException(Exception ex)
    {
        var sb = new StringBuilder();
        sb.Append(ex.GetType().FullName ?? ex.GetType().Name)
          .Append(": ")
          .Append(ServiceLib.Services.DiagnosticArchive.Redact(ex.Message ?? string.Empty));
        if (ex.InnerException is { } inner)
        {
            sb.Append(" | Inner=")
              .Append(inner.GetType().Name)
              .Append(": ")
              .Append(ServiceLib.Services.DiagnosticArchive.Redact(inner.Message ?? string.Empty));
        }
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
        {
            var topFrames = ex.StackTrace
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Take(4)
                .Select(line => ServiceLib.Services.DiagnosticArchive.Redact(line.Trim()));
            sb.Append(" | Stack=").Append(string.Join(" <- ", topFrames));
        }
        return sb.ToString();
    }
}

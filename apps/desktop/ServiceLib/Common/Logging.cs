using NLog;
using NLog.Config;
using NLog.Targets;

namespace ServiceLib.Common;

public class Logging
{
    private static readonly Logger _logger1 = LogManager.GetLogger("Log1");
    private static readonly Logger _logger2 = LogManager.GetLogger("Log2");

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
        FileTarget fileTarget = new();
        config.AddTarget("file", fileTarget);
        fileTarget.Layout = "${longdate}-${level:uppercase=true} ${message}";
        fileTarget.FileName = Utils.GetLogPath("${shortdate}.txt");
        fileTarget.ArchiveAboveSize = 5 * 1024 * 1024;
        fileTarget.MaxArchiveFiles = 6;
        var asyncTarget = new NLog.Targets.Wrappers.AsyncTargetWrapper(fileTarget, 2048, NLog.Targets.Wrappers.AsyncTargetWrapperOverflowAction.Discard);
        config.LoggingRules.Add(new LoggingRule("*", LogLevel.Debug, LogLevel.Info, asyncTarget));
        config.LoggingRules.Add(new LoggingRule("*", LogLevel.Warn, LogLevel.Fatal, fileTarget));
        LogManager.Configuration = config;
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

        strContent = ServiceLib.Services.DiagnosticArchive.Redact(strContent);
        // Keep arbitrary runtime output in the redacted session viewer only.
        // On disk even unrecognized credentials must not be persisted.
        _logger1.Info("Application activity. Redacted details are available in the active session.");
        AppEvents.SendMsgViewRequested.Publish($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-INFO {strContent}");
    }

    public static void SaveLog(string strTitle, Exception ex)
    {
        if (IsQuietPreparation || !LogManager.IsLoggingEnabled())
        {
            return;
        }

        strTitle = ServiceLib.Services.DiagnosticArchive.Redact(strTitle);
        // Persist fixed categories, never exception strings, stack text, or
        // caller-controlled labels. Keep redacted context in the live viewer.
        switch (ex)
        {
            case OperationCanceledException: _logger2.Error("An operation was cancelled."); break;
            case TimeoutException: _logger2.Error("An operation timed out."); break;
            case System.Net.Http.HttpRequestException: _logger2.Error("An HTTP request failed."); break;
            case UnauthorizedAccessException: _logger2.Error("An operation was denied by local permissions."); break;
            case IOException: _logger2.Error("An input/output operation failed."); break;
            case System.Text.Json.JsonException: _logger2.Error("Structured data could not be read."); break;
            default: _logger2.Error("An application operation failed."); break;
        }
        AppEvents.SendMsgViewRequested.Publish($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-ERROR {strTitle}: {ServiceLib.Services.DiagnosticArchive.Redact(ex.Message)}");
    }
}

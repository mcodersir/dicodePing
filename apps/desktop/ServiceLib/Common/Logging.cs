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
        _logger1.Info(strContent);
        AppEvents.SendMsgViewRequested.Publish($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-INFO {strContent}");
    }

    public static void SaveLog(string strTitle, Exception ex)
    {
        if (IsQuietPreparation || !LogManager.IsLoggingEnabled())
        {
            return;
        }

        strTitle = ServiceLib.Services.DiagnosticArchive.Redact(strTitle ?? string.Empty);
        var formatted = FormatRedactedException(ex);
        _logger2.Error($"{strTitle}: {formatted}");
        AppEvents.SendMsgViewRequested.Publish($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}-ERROR {strTitle}: {ServiceLib.Services.DiagnosticArchive.Redact(ex.Message ?? string.Empty)}");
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

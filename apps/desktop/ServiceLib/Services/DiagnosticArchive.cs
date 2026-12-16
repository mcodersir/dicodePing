using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ServiceLib.Services;

public static class DiagnosticArchive
{
    private static readonly Regex StructuredSecret = new(
        """((?:\\u0022|\\?")(?:xdriveSettings|secrets)(?:\\u0022|\\?")\s*:\s*)((?:\\u0022|\\?")|\{|\[)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string RedactStructuredSecrets(string text)
    {
        var match = StructuredSecret.Match(text);
        if (!match.Success) return text;
        var safe = new StringBuilder(text.Length);
        var cursor = 0;
        while (match.Success)
        {
            var start = match.Groups[2].Index;
            var embedded = text[match.Index] == '\\';
            safe.Append(text, cursor, start - cursor)
                .Append(embedded ? "\\\"[redacted]\\\"" : "\"[redacted]\"");
            cursor = FindStructuredValueEnd(text, start, embedded);
            match = StructuredSecret.Match(text, cursor);
        }
        return safe.Append(text, cursor, text.Length - cursor).ToString();
    }

    private static int FindStructuredValueEnd(string text, int cursor, bool embedded)
    {
        // Match JSON containers without a regex over secret data. Also accept
        // a single JSON-escaped layer when a logger prints a config as a string.
        char Read()
        {
            var value = text[cursor++];
            if (!embedded || value != '\\' || cursor == text.Length) return value;
            if (text[cursor] is '\\' or '"') return text[cursor++];
            if (text[cursor] == 'u' && cursor + 5 <= text.Length &&
                ushort.TryParse(text.AsSpan(cursor + 1, 4), System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture, out var decoded))
            {
                cursor += 5;
                return (char)decoded;
            }
            return value;
        }

        bool SkipString()
        {
            while (cursor < text.Length)
            {
                var value = Read();
                if (value == '\\' && cursor < text.Length) Read();
                else if (value == '"') return true;
            }
            return false;
        }

        var opening = Read();
        if (opening == '"') { SkipString(); return cursor; }
        var closers = new Stack<char>();
        closers.Push(opening == '{' ? '}' : ']');
        while (cursor < text.Length)
        {
            var value = Read();
            switch (value)
            {
                case '"': if (!SkipString()) return text.Length; break;
                case '{': closers.Push('}'); break;
                case '[': closers.Push(']'); break;
                case '}':
                case ']':
                    if (closers.Pop() != value) return text.Length;
                    if (closers.Count == 0) return cursor;
                    break;
            }
        }
        return text.Length;
    }


    public static string Redact(string text)
    {
        text = RedactStructuredSecrets(text);
        text = Regex.Replace(text, @"(?i)(""(?:access_token|refresh_token|session_token|sessionToken|authPW|password|token|authorization|private_key|privateKey|secret)""\s*:\s*)""(?:\\.|[^""\\])*""", "$1\"[redacted]\"", RegexOptions.None, TimeSpan.FromSeconds(1));
        foreach (var pattern in new[] {
            @"(?i)Bearer\s+[^\s""']+",
            @"(?i)(?:vless|vmess|trojan|ss|socks5?)://[^\s""']+",
            @"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}",
            @"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b" })
            text = Regex.Replace(text, pattern, "[redacted]", RegexOptions.None, TimeSpan.FromSeconds(1));
        return Regex.Replace(text, "(?i)(\"?(?:access_token|refresh_token|session_token|sessionToken|authPW|password|token|authorization|private_key|privateKey|secret)\"?\\s*[:=]\\s*\"?)[^\"\\s,}]+", "$1[redacted]", RegexOptions.None, TimeSpan.FromSeconds(1));
    }

    public static void Write(Stream output)
    {
        Logging.Flush();
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        void Add(string name, string text) {
            using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), Encoding.UTF8);
            writer.Write(Redact(text));
        }
        Add("manifest.json", System.Text.Json.JsonSerializer.Serialize(new {
            schema = 2, created_utc = DateTimeOffset.UtcNow, timezone = TimeZoneInfo.Local.Id,
            app = Utils.GetVersion(), os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            core_running = CoreManager.Instance.IsRunning, core = AppManager.Instance.RunningCoreType.ToString(),
            tun = AppManager.Instance.Config.TunModeItem.EnableTun,
            direct_connect_timeout_seconds = Global.DirectDownloadConnect.TotalSeconds,
            proxy_connect_timeout_seconds = Global.ProxyDownloadConnect.TotalSeconds
        }));
        string interfaces;
        try { interfaces = string.Join("\n", NetworkInterface.GetAllNetworkInterfaces().Select(n => $"interface={n.Name}; type={n.NetworkInterfaceType}; status={n.OperationalStatus}")); }
        catch (Exception error) { interfaces = "interfaces unavailable: " + error.GetType().Name; }
        Add("system.txt", $"version={Utils.GetVersion()}\nos={RuntimeInformation.OSDescription}\narchitecture={RuntimeInformation.ProcessArchitecture}\nruntime={RuntimeInformation.FrameworkDescription}\ntun={AppManager.Instance.Config.TunModeItem.EnableTun}\ncore={AppManager.Instance.RunningCoreType}\n" +
            interfaces);
        var sessionLogs = Logging.GetSessionHistorySnapshot();
        if (!string.IsNullOrEmpty(sessionLogs))
            Add("logs/session-recent.txt", sessionLogs);
        var logRoot = Utils.GetLogPath("");
        if (Directory.Exists(logRoot))
        {
            const long MaxTotalLogBytes = 16 * 1024 * 1024;
            const int PerFileCapBytes = 2 * 1024 * 1024;
            long totalIncluded = 0;
            foreach (var file in Directory.EnumerateFiles(logRoot, "*.txt", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(30))
            {
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var remainingBudget = MaxTotalLogBytes - totalIncluded;
                    if (remainingBudget <= 0) break;
                    var bytesToRead = (int)Math.Min(Math.Min(stream.Length, PerFileCapBytes), remainingBudget);
                    if (stream.Length > bytesToRead) stream.Seek(-bytesToRead, SeekOrigin.End);
                    using var reader = new StreamReader(stream, Encoding.UTF8, true);
                    var relPath = Path.GetRelativePath(logRoot, file).Replace('\\', '/');
                    Add("logs/" + relPath, reader.ReadToEnd());
                    totalIncluded += bytesToRead;
                }
                catch
                {
                    // Skip locked or vanishing log files without aborting archive export.
                }
            }
        }
        Add("connection-health.tsv", ConnectionHealthDiagnostics.Snapshot());
        Add("README.txt", "Application logs (current and archived), system versions and recent availability check timings. connection-health.tsv contains only trigger, stage, route category, outcome and milliseconds; it does not measure video throughput. No account vault, database, subscriptions or raw proxy configurations are included. Review before sharing.");
    }
}

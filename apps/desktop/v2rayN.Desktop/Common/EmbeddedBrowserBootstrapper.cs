using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using ServiceLib.Enums;
using ServiceLib.Manager;

namespace v2rayN.Desktop.Views;

internal sealed record EmbeddedBrowserBootstrapProgress(
    string Stage,
    string Message,
    double? Percent,
    bool IsIndeterminate,
    long DownloadedBytes = 0,
    long TotalBytes = 0);

internal static class EmbeddedBrowserBootstrapper
{
    internal const string WebView2ClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    internal const string WebView2BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    internal const string WebView2StandaloneX64Url = "https://go.microsoft.com/fwlink/p/?LinkId=2124701";
    internal const string WebView2StandaloneX86Url = "https://go.microsoft.com/fwlink/p/?LinkId=2099617";
    internal const string WebView2StandaloneArm64Url = "https://go.microsoft.com/fwlink/p/?LinkId=2099616";
    private const long MinStandaloneBytes = 50L * 1024 * 1024;
    private const long MinBootstrapperBytes = 100L * 1024;

    private static readonly string[] WindowsRegistryPaths =
    [
        $@"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{WebView2ClientGuid}",
        $@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{WebView2ClientGuid}",
    ];

    private static readonly string WindowsHkcuPath =
        $@"Software\Microsoft\EdgeUpdate\Clients\{WebView2ClientGuid}";

    internal static bool IsWindowsWebView2Installed()
    {
        if (!OperatingSystem.IsWindows())
            return true;

        return TryGetInstalledWebView2Version(out _);
    }

    [SupportedOSPlatform("windows")]
    internal static bool TryGetInstalledWebView2Version(out string? version)
    {
        version = null;
        try
        {
            foreach (var subKeyPath in WindowsRegistryPaths)
            {
                using var hklm = Registry.LocalMachine.OpenSubKey(subKeyPath);
                if (IsValidProductVersion(hklm?.GetValue("pv") as string, out version))
                    return true;
            }

            using var hkcu = Registry.CurrentUser.OpenSubKey(WindowsHkcuPath);
            if (IsValidProductVersion(hkcu?.GetValue("pv") as string, out version))
                return true;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("WebView2 registry check", ex);
        }

        return false;
    }

    internal static bool IsValidProductVersion(string? raw, out string? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        if (trimmed == "0.0.0.0")
            return false;

        if (!Version.TryParse(trimmed, out var parsed) || parsed.Major < 86)
            return false;

        version = trimmed;
        return true;
    }

    internal static string GetWindowsStandaloneInstallerUrl(Architecture? arch = null) =>
        (arch ?? RuntimeInformation.OSArchitecture) switch
        {
            Architecture.Arm64 => WebView2StandaloneArm64Url,
            Architecture.X86 => WebView2StandaloneX86Url,
            _ => WebView2StandaloneX64Url,
        };

    internal static string GetCachedWindowsInstallerPath(Architecture? arch = null)
    {
        var resolved = arch ?? RuntimeInformation.OSArchitecture;
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DicodePing",
            "cache",
            "WebView2");
        return Path.Combine(root, $"MicrosoftEdgeWebView2RuntimeInstaller-{resolved}.exe");
    }

    internal static string? LastCachedInstallerPath { get; private set; }

    internal static Task<bool> EnsureWindowsWebView2Async(
        Action<string> reportStatus,
        CancellationToken token = default) =>
        EnsureWindowsWebView2Async(progress => reportStatus(progress.Message), token);

    internal static async Task<bool> EnsureWindowsWebView2Async(
        Action<EmbeddedBrowserBootstrapProgress> reportProgress,
        CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        if (IsWindowsWebView2Installed())
        {
            reportProgress(new EmbeddedBrowserBootstrapProgress("done", string.Empty, 100, false));
            return true;
        }

        var installerPath = GetCachedWindowsInstallerPath();
        Directory.CreateDirectory(Path.GetDirectoryName(installerPath)!);
        var url = GetWindowsStandaloneInstallerUrl();
        var minSize = MinStandaloneBytes;

        try
        {
            if (!IsValidCachedInstaller(installerPath, minSize))
            {
                var downloaded = await DownloadWithProgressAsync(url, installerPath, minSize, reportProgress, token);
                if (!downloaded)
                {
                    // Fallback to official lightweight bootstrapper if standalone CDN could not finish
                    var fallbackPath = Path.Combine(Path.GetDirectoryName(installerPath)!, "MicrosoftEdgeWebview2Setup.exe");
                    reportProgress(new EmbeddedBrowserBootstrapProgress(
                        "downloading",
                        FoxUi.T(
                            "در حال تلاش با نصب‌کنندهٔ جایگزین رسمی WebView2…",
                            "Trying fallback official WebView2 installer…"),
                        null,
                        true));
                    if (!await DownloadWithProgressAsync(WebView2BootstrapperUrl, fallbackPath, MinBootstrapperBytes, reportProgress, token))
                    {
                        reportProgress(new EmbeddedBrowserBootstrapProgress(
                            "failed",
                            FoxUi.T(
                                "دانلود پیش‌نیاز WebView2 ناموفق بود. اتصال اینترنت را بررسی کنید یا نصب دستی را بزنید.",
                                "Failed to download WebView2 Runtime. Check your connection or use manual install."),
                            0,
                            false));
                        return false;
                    }
                    installerPath = fallbackPath;
                }
            }
            else
            {
                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "downloading",
                    FoxUi.T(
                        "فایل آمادهٔ نصب WebView2 در حافظهٔ موقت پیدا شد؛ آمادهٔ نصب…",
                        "Found cached WebView2 installer; starting setup…"),
                    100,
                    false));
            }

            LastCachedInstallerPath = installerPath;

            var installed = await RunWindowsInstallerWithProgressAsync(
                installerPath,
                elevate: false,
                reportProgress,
                token);

            if (!installed)
            {
                installed = await RunWindowsInstallerWithProgressAsync(
                    installerPath,
                    elevate: true,
                    reportProgress,
                    token);
            }

            if (installed)
            {
                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "done",
                    FoxUi.T("نصب WebView2 Runtime با موفقیت انجام شد.", "WebView2 Runtime installed successfully."),
                    100,
                    false));
                TryDeleteFile(installerPath);
                LastCachedInstallerPath = null;
                return true;
            }

            reportProgress(new EmbeddedBrowserBootstrapProgress(
                "failed",
                FoxUi.T(
                    "نصب خودکار WebView2 کامل نشد یا دسترسی رد شد. از دکمهٔ «نصب با پنجرهٔ ویندوز» استفاده کنید.",
                    "Automatic WebView2 setup did not complete. Use 'Install via Windows Wizard' below."),
                0,
                false));
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("WebView2 bootstrap", ex);
            reportProgress(new EmbeddedBrowserBootstrapProgress(
                "failed",
                FoxUi.T(
                    "خطا هنگام دریافت یا نصب WebView2 Runtime رخ داد. دوباره تلاش کنید.",
                    "Error while downloading or installing WebView2 Runtime. Please retry."),
                0,
                false));
            return false;
        }
    }

    internal static bool TryLaunchInteractiveWindowsInstaller(out string? errorMessage)
    {
        errorMessage = null;
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var path = LastCachedInstallerPath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                Process.Start(new ProcessStartInfo(path, "/install")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                });
                return true;
            }

            Process.Start(new ProcessStartInfo(GetWindowsStandaloneInstallerUrl())
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            Logging.SaveLog("WebView2 interactive installer launch", ex);
            return false;
        }
    }

    internal static bool IsValidCachedInstaller(string path, long minBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < minBytes)
                return false;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> header = stackalloc byte[2];
            if (stream.Read(header) != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
                return false;

            // Verify Microsoft Authenticode signature on Windows
            if (OperatingSystem.IsWindows())
            {
                try
                {
#pragma warning disable SYSLIB0057
                    using var cert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
                    if (!cert.Subject.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                catch
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> DownloadWithProgressAsync(
        string url,
        string destinationPath,
        long minBytes,
        Action<EmbeddedBrowserBootstrapProgress> reportProgress,
        CancellationToken token)
    {
        var partPath = destinationPath + ".part";
        TryDeleteFile(partPath);

        var candidates = BuildDownloadHttpCandidates();
        foreach (var candidate in candidates)
        {
            try
            {
                using var handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(15),
                    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                    AllowAutoRedirect = true,
                };
                if (candidate.Proxy is not null)
                {
                    handler.Proxy = candidate.Proxy;
                    handler.UseProxy = true;
                }

                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 DicodePing-WebView2Setup");

                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "downloading",
                    FoxUi.T(
                        $"در حال اتصال برای دانلود WebView2 ({candidate.LabelFa})…",
                        $"Connecting to download WebView2 ({candidate.LabelEn})…"),
                    null,
                    true));

                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? -1L;
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buffer = new byte[65536];
                    long downloaded = 0;
                    var sw = Stopwatch.StartNew();
                    var lastReportMs = -500L;

                    while (true)
                    {
                        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        readTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                        var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), readTimeout.Token);
                        if (read == 0)
                            break;

                        await output.WriteAsync(buffer.AsMemory(0, read), token);
                        downloaded += read;

                        if (sw.ElapsedMilliseconds - lastReportMs >= 200)
                        {
                            lastReportMs = sw.ElapsedMilliseconds;
                            reportProgress(FormatDownloadProgress(downloaded, totalBytes, sw.Elapsed));
                        }
                    }

                    await output.FlushAsync(token);
                    reportProgress(FormatDownloadProgress(downloaded, totalBytes > 0 ? totalBytes : downloaded, sw.Elapsed));
                }

                var fileInfo = new FileInfo(partPath);
                if (!fileInfo.Exists || fileInfo.Length < minBytes)
                {
                    TryDeleteFile(partPath);
                    continue;
                }

                File.Move(partPath, destinationPath, overwrite: true);
                if (IsValidCachedInstaller(destinationPath, minBytes))
                    return true;

                TryDeleteFile(destinationPath);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                TryDeleteFile(partPath);
                throw;
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"WebView2 download ({candidate.LabelEn})", ex);
                TryDeleteFile(partPath);
            }
        }

        return false;
    }

    private static EmbeddedBrowserBootstrapProgress FormatDownloadProgress(long downloaded, long total, TimeSpan elapsed)
    {
        var dlMb = downloaded / (1024.0 * 1024.0);
        var mbps = elapsed.TotalSeconds > 0.4 ? dlMb / elapsed.TotalSeconds : 0.0;
        if (total > 0)
        {
            var totMb = total / (1024.0 * 1024.0);
            var pct = Math.Clamp(downloaded * 100.0 / total, 0.0, 100.0);
            return new EmbeddedBrowserBootstrapProgress(
                "downloading",
                FoxUi.T(
                    $"در حال دانلود \u2066WebView2 Runtime\u2069: \u2066{pct:0}%\u2069 (\u2066{dlMb:0.0} / {totMb:0.0} MB\u2069 — \u2066{mbps:0.0} MB/s\u2069)",
                    $"Downloading WebView2 Runtime: {pct:0}% ({dlMb:0.0} / {totMb:0.0} MB — {mbps:0.0} MB/s)"),
                pct,
                false,
                downloaded,
                total);
        }

        return new EmbeddedBrowserBootstrapProgress(
            "downloading",
            FoxUi.T(
                $"در حال دانلود \u2066WebView2 Runtime\u2069: \u2066{dlMb:0.0} MB\u2069 (\u2066{mbps:0.0} MB/s\u2069)",
                $"Downloading WebView2 Runtime: {dlMb:0.0} MB ({mbps:0.0} MB/s)"),
            null,
            true,
            downloaded,
            0);
    }

    private static List<(IWebProxy? Proxy, string LabelFa, string LabelEn)> BuildDownloadHttpCandidates()
    {
        var list = new List<(IWebProxy? Proxy, string LabelFa, string LabelEn)>
        {
            (null, "اتصال مستقیم", "Direct"),
        };
        try
        {
            if (CoreManager.Instance.IsRunning)
            {
                var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
                if (socksPort > 0)
                {
                    list.Add((new WebProxy($"socks5://127.0.0.1:{socksPort}"), "پروکسی فعال برنامه", "Active Tunnel Proxy"));
                }
            }
        }
        catch
        {
        }
        return list;
    }

    private static async Task<bool> RunWindowsInstallerWithProgressAsync(
        string installerPath,
        bool elevate,
        Action<EmbeddedBrowserBootstrapProgress> reportProgress,
        CancellationToken token)
    {
        try
        {
            var startInfo = new ProcessStartInfo(installerPath, "/silent /install")
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Verb = elevate ? "runas" : string.Empty,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
                return false;

            var sw = Stopwatch.StartNew();
            var deadline = TimeSpan.FromSeconds(110);

            while (!process.HasExited)
            {
                token.ThrowIfCancellationRequested();

                if (IsWindowsWebView2Installed())
                {
                    reportProgress(new EmbeddedBrowserBootstrapProgress(
                        "verifying",
                        FoxUi.T("پیش‌نیاز WebView2 شناسایی شد؛ در حال نهایی‌سازی…", "WebView2 detected; finalizing…"),
                        95,
                        false));
                    using var settle = CancellationTokenSource.CreateLinkedTokenSource(token);
                    settle.CancelAfter(TimeSpan.FromSeconds(5));
                    try { await process.WaitForExitAsync(settle.Token); } catch { }
                    return true;
                }

                var secs = (int)sw.Elapsed.TotalSeconds;
                var msg = elevate
                    ? FoxUi.T(
                        $"در حال نصب \u2066WebView2 Runtime\u2069 با دسترسی مدیر (\u2066{secs}\u2069 ثانیه)… اگر پنجرهٔ UAC باز شد تأیید کنید.",
                        $"Installing WebView2 Runtime as administrator ({secs}s)… Accept UAC if prompted.")
                    : FoxUi.T(
                        $"در حال نصب آفلاین \u2066WebView2 Runtime\u2069 (\u2066{secs}\u2069 ثانیه)… لطفاً صبر کنید.",
                        $"Installing WebView2 Runtime offline ({secs}s)… Please wait.");

                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "installing",
                    msg,
                    Math.Min(92, 10 + (sw.Elapsed.TotalSeconds * 1.4)),
                    false));

                if (sw.Elapsed >= deadline)
                {
                    Logging.SaveLog($"WebView2 installer (elevate={elevate}) timed out after {secs}s; killing hung process.");
                    try { process.Kill(entireProcessTree: true); } catch { }
                    return IsWindowsWebView2Installed();
                }

                await Task.Delay(1000, token);
            }

            if (IsWindowsWebView2Installed())
                return true;

            Logging.SaveLog($"WebView2 installer (elevate={elevate}) exited with code {process.ExitCode}, registry pv missing.");
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"WebView2 installer launch (elevate={elevate})", ex);
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    internal static (bool HasWebKit, bool HasXwayland) CheckLinuxDependencies()
    {
        if (!OperatingSystem.IsLinux())
            return (true, true);

        var hasWebKit = new[]
        {
            "/usr/lib/libwebkit2gtk-4.1.so.0",
            "/usr/lib64/libwebkit2gtk-4.1.so.0",
            "/usr/lib/x86_64-linux-gnu/libwebkit2gtk-4.1.so.0",
            "/usr/lib/aarch64-linux-gnu/libwebkit2gtk-4.1.so.0",
        }.Any(File.Exists);

        if (!hasWebKit)
        {
            try
            {
                foreach (var dir in new[] { "/usr/lib", "/usr/lib64" }.Where(Directory.Exists))
                {
                    if (Directory.EnumerateFiles(dir, "libwebkit2gtk-4.1.so*", SearchOption.AllDirectories).Any())
                    {
                        hasWebKit = true;
                        break;
                    }
                }
            }
            catch
            {
            }
        }

        var hasXwayland = File.Exists("/usr/bin/Xwayland") || File.Exists("/usr/sbin/Xwayland");
        if (!hasXwayland)
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            hasXwayland = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Any(dir => File.Exists(Path.Combine(dir, "Xwayland")));
        }

        return (hasWebKit, hasXwayland);
    }

    internal static (string ShellCommand, string PackageSummaryFa, string PackageSummaryEn) DetectLinuxPackagePlan()
    {
        var osRelease = File.Exists("/etc/os-release")
            ? File.ReadAllText("/etc/os-release").ToLowerInvariant()
            : string.Empty;

        if (osRelease.Contains("arch", StringComparison.Ordinal)
            || osRelease.Contains("manjaro", StringComparison.Ordinal)
            || osRelease.Contains("endeavouros", StringComparison.Ordinal)
            || osRelease.Contains("cachyos", StringComparison.Ordinal))
        {
            return (
                "pacman -S --noconfirm --needed webkit2gtk-4.1 xorg-xwayland",
                "Arch: \u2066webkit2gtk-4.1\u2069 و \u2066xorg-xwayland\u2069",
                "Arch: webkit2gtk-4.1 & xorg-xwayland");
        }

        if (osRelease.Contains("fedora", StringComparison.Ordinal)
            || osRelease.Contains("rhel", StringComparison.Ordinal)
            || osRelease.Contains("centos", StringComparison.Ordinal)
            || osRelease.Contains("rocky", StringComparison.Ordinal)
            || osRelease.Contains("almalinux", StringComparison.Ordinal))
        {
            return (
                "dnf install -y webkit2gtk4.1 xorg-x11-server-Xwayland",
                "Fedora/RHEL: \u2066webkit2gtk4.1\u2069 و \u2066xorg-x11-server-Xwayland\u2069",
                "Fedora/RHEL: webkit2gtk4.1 & xorg-x11-server-Xwayland");
        }

        if (osRelease.Contains("suse", StringComparison.Ordinal))
        {
            return (
                "zypper --non-interactive install libwebkit2gtk-4_1-0 xwayland",
                "openSUSE: \u2066libwebkit2gtk-4_1-0\u2069 و \u2066xwayland\u2069",
                "openSUSE: libwebkit2gtk-4_1-0 & xwayland");
        }

        return (
            "apt-get update && apt-get install -y libwebkit2gtk-4.1-0 xwayland",
            "Debian/Ubuntu: \u2066libwebkit2gtk-4.1-0\u2069 و \u2066xwayland\u2069",
            "Debian/Ubuntu: libwebkit2gtk-4.1-0 & xwayland");
    }

    internal static Task<bool> InstallLinuxDependenciesAsync(
        Action<string> reportStatus,
        CancellationToken token = default) =>
        InstallLinuxDependenciesAsync(progress => reportStatus(progress.Message), token);

    internal static async Task<bool> InstallLinuxDependenciesAsync(
        Action<EmbeddedBrowserBootstrapProgress> reportProgress,
        CancellationToken token = default)
    {
        if (!OperatingSystem.IsLinux())
            return false;

        var (shellCommand, summaryFa, summaryEn) = DetectLinuxPackagePlan();
        reportProgress(new EmbeddedBrowserBootstrapProgress(
            "installing",
            FoxUi.T(
                $"در حال نصب خودکار پیش‌نیازها ({summaryFa})…",
                $"Installing prerequisites ({summaryEn})…"),
            null,
            true));

        try
        {
            var startInfo = new ProcessStartInfo("pkexec")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("sh");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(shellCommand);

            using var process = Process.Start(startInfo);
            if (process is null)
                return false;

            var lastLine = string.Empty;
            var readOut = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        lastLine = line.Trim();
                }
            }, token);
            var readErr = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync(token) is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        lastLine = line.Trim();
                }
            }, token);

            var sw = Stopwatch.StartNew();
            var deadline = TimeSpan.FromMinutes(5);
            while (!process.HasExited)
            {
                token.ThrowIfCancellationRequested();
                var secs = (int)sw.Elapsed.TotalSeconds;
                var detail = string.IsNullOrWhiteSpace(lastLine) ? string.Empty : $"\n{lastLine}";
                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "installing",
                    FoxUi.T(
                        $"در حال نصب پیش‌نیازهای لینوکس ({summaryFa} — \u2066{secs}\u2069 ثانیه)…{detail}",
                        $"Installing Linux prerequisites ({summaryEn} — {secs}s)…{detail}"),
                    null,
                    true));
                if (sw.Elapsed >= deadline)
                {
                    try { process.Kill(entireProcessTree: true); } catch { }
                    return false;
                }
                await Task.Delay(1000, token);
            }

            try { await Task.WhenAll(readOut, readErr); } catch { }
            if (process.ExitCode == 0)
            {
                reportProgress(new EmbeddedBrowserBootstrapProgress(
                    "done",
                    FoxUi.T("پیش‌نیازهای مرورگر داخلی نصب شدند.", "Embedded browser prerequisites installed."),
                    100,
                    false));
                return true;
            }

            reportProgress(new EmbeddedBrowserBootstrapProgress(
                "failed",
                GetFailureHint(),
                0,
                false));
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Linux embedded browser pkexec install", ex);
            reportProgress(new EmbeddedBrowserBootstrapProgress(
                "failed",
                GetFailureHint(),
                0,
                false));
            return false;
        }
    }

    internal static string GetFailureHint()
    {
        if (OperatingSystem.IsLinux())
        {
            var (hasWebKit, hasXwayland) = CheckLinuxDependencies();
            var missing = new List<string>();
            if (!hasWebKit) missing.Add("\u2066libwebkit2gtk-4.1\u2069");
            if (!hasXwayland) missing.Add("\u2066XWayland\u2069");
            var missingText = missing.Count > 0 ? $" ({string.Join(" / ", missing)})" : "";
            return FoxUi.T(
                $"مرورگر داخلی آماده نشد{missingText}. بسته‌های \u2066WebKitGTK 4.1\u2069 و \u2066XWayland\u2069 را نصب کنید (Arch: \u2066webkit2gtk-4.1\u2069 و \u2066xorg-xwayland\u2069؛ Debian: \u2066libwebkit2gtk-4.1-0\u2069 و \u2066xwayland\u2069) یا از دکمهٔ نصب خودکار استفاده کنید.",
                "The embedded browser could not start. Install WebKitGTK 4.1 and XWayland (Arch: webkit2gtk-4.1 & xorg-xwayland; Debian: libwebkit2gtk-4.1-0 & xwayland), or click Auto-Install Packages.");
        }

        if (OperatingSystem.IsMacOS())
        {
            return FoxUi.T(
                "مرورگر داخلی روی macOS آماده نشد. می‌توانید با دکمهٔ «باز کردن در مرورگر سیستم» یا دوباره تلاش کردن ادامه دهید.",
                "The embedded browser could not start on macOS. You can retry or continue with \"Open in system browser\".");
        }

        return FoxUi.T(
            "مرورگر داخلی آماده نشد. در ویندوز \u2066Microsoft Edge WebView2 Runtime\u2069 را نصب یا به‌روزرسانی کنید و دوباره تلاش کنید.",
            "The embedded browser could not start. Install or update Microsoft Edge WebView2 Runtime on Windows, then retry.");
    }
}

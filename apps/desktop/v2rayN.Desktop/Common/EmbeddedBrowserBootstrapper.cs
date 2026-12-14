using System.Diagnostics;
using System.Net.Http;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace v2rayN.Desktop.Views;

internal static class EmbeddedBrowserBootstrapper
{
    internal const string WebView2ClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    internal const string WebView2BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    private const long MinInstallerBytes = 100 * 1024;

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

    internal static async Task<bool> EnsureWindowsWebView2Async(
        Action<string> reportStatus,
        CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        if (IsWindowsWebView2Installed())
            return true;

        var tempInstaller = Path.Combine(
            Path.GetTempPath(),
            $"MicrosoftEdgeWebView2Setup-{Guid.NewGuid():N}.exe");

        try
        {
            reportStatus(FoxUi.T(
                "پیش‌نیاز \u2066Microsoft Edge WebView2\u2069 نصب نیست. در حال دانلود نصب‌کنندهٔ رسمی…",
                "Microsoft Edge WebView2 Runtime is missing. Downloading official bootstrapper…"));

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            using (var response = await http.GetAsync(WebView2BootstrapperUrl, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(tempInstaller, FileMode.Create, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output, token);
            }

            var info = new FileInfo(tempInstaller);
            if (!info.Exists || info.Length <= MinInstallerBytes)
            {
                reportStatus(FoxUi.T(
                    "فایل نصب‌کنندهٔ \u2066WebView2\u2069 کامل دانلود نشد.",
                    "Downloaded WebView2 bootstrapper was incomplete or too small."));
                return false;
            }

            reportStatus(FoxUi.T(
                "در حال نصب \u2066Microsoft Edge WebView2 Runtime\u2069… لطفاً صبر کنید.",
                "Installing Microsoft Edge WebView2 Runtime… Please wait."));

            var exitCode = await RunWindowsInstallerAsync(tempInstaller, elevate: false, token);
            if (exitCode != 0 && !IsWindowsWebView2Installed())
            {
                exitCode = await RunWindowsInstallerAsync(tempInstaller, elevate: true, token);
            }

            var installed = IsWindowsWebView2Installed();
            if (!installed)
            {
                Logging.SaveLog($"WebView2 installer finished with code {exitCode}, registry pv still missing.");
            }
            return installed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("WebView2 bootstrap", ex);
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(tempInstaller))
                    File.Delete(tempInstaller);
            }
            catch
            {
            }
        }
    }

    private static async Task<int> RunWindowsInstallerAsync(string installerPath, bool elevate, CancellationToken token)
    {
        try
        {
            var startInfo = new ProcessStartInfo(installerPath, "/silent /install")
            {
                UseShellExecute = elevate,
                CreateNoWindow = !elevate,
                Verb = elevate ? "runas" : string.Empty,
            };
            using var process = Process.Start(startInfo);
            if (process is null)
                return -1;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"WebView2 installer launch (elevate={elevate})", ex);
            return -1;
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

    internal static async Task<bool> InstallLinuxDependenciesAsync(
        Action<string> reportStatus,
        CancellationToken token = default)
    {
        if (!OperatingSystem.IsLinux())
            return false;

        var (shellCommand, summaryFa, summaryEn) = DetectLinuxPackagePlan();
        reportStatus(FoxUi.T(
            $"در حال نصب خودکار پیش‌نیازها ({summaryFa})…",
            $"Installing prerequisites ({summaryEn})…"));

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

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Linux embedded browser pkexec install", ex);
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

        return FoxUi.T(
            "مرورگر داخلی آماده نشد. در ویندوز \u2066Microsoft Edge WebView2 Runtime\u2069 را نصب یا به‌روزرسانی کنید و دوباره تلاش کنید.",
            "The embedded browser could not start. Install or update Microsoft Edge WebView2 Runtime on Windows, then retry.");
    }
}

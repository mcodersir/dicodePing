using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;

namespace v2rayN.Desktop;

internal class Program
{
    public static EventWaitHandle ProgramStarted;
    private static Mutex? _instanceMutex;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            Run(args);
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            try
            {
                Logging.SaveLog("Unhandled exception during startup or shutdown", ex);
                Logging.Flush();
            }
            catch { }
            // WinExe has no console; without a native dialog a startup failure looks like a silent exit.
            if (OperatingSystem.IsWindows())
                ShowStartupError();
            else
                Console.Error.WriteLine("DicodePing could not start. See diagnostic logs.");
        }
    }

    private static void Run(string[] args)
    {
        if (OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            ShowUnsupportedWindowsMessage();
            Environment.ExitCode = 1;
            return;
        }

        if (ServiceLib.Services.WindowsSystemLocationService.TryHandleCommandLineArgs(args))
            return;

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var candidates = new[]
            {
                Environment.GetEnvironmentVariable("DICODE_DATA_DIR") is { Length: > 0 } isolatedData
                    ? Path.Combine(isolatedData, "WebView2")
                    : null,
                !string.IsNullOrWhiteSpace(localAppData)
                    ? Path.Combine(localAppData, "DicodePing", "WebView2")
                    : null,
                Path.Combine(Path.GetTempPath(), "DicodePing", "WebView2"),
            };
            foreach (var webView2Dir in candidates)
            {
                if (string.IsNullOrWhiteSpace(webView2Dir)) continue;
                try
                {
                    Directory.CreateDirectory(webView2Dir);
                    Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", webView2Dir);
                    break;
                }
                catch
                {
                }
            }
        }
        // Avalonia's embedded WebKitGTK host uses X11. Select the same GTK
        // backend before either toolkit initializes in a KDE Wayland session.
        if (OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Environment.SetEnvironmentVariable("GDK_BACKEND", "x11");
            // The sign-in view does not need compositing. Avoid native WebKit
            // renderer crashes with XWayland/software-only display drivers.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBKIT_DISABLE_COMPOSITING_MODE")))
                Environment.SetEnvironmentVariable("WEBKIT_DISABLE_COMPOSITING_MODE", "1");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER")))
                Environment.SetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER", "1");
        }
        if (!RequireAdministrator())
        {
            Environment.Exit(0);
            return;
        }

        if (OperatingSystem.IsLinux() && !LinuxStartupAccess.CanStart())
        {
            Environment.ExitCode = 1;
            return;
        }

        if (!OnStartup(args))
            return;

        BuildAvaloniaApp(args.Contains("--software-rendering", StringComparer.OrdinalIgnoreCase))
            .StartWithClassicDesktopLifetime(args);
    }

    private static void ShowStartupError()
    {
        try
        {
            _ = MessageBoxW(IntPtr.Zero,
                "DicodePing could not start. Please collect the diagnostic logs and check that your Windows version is supported.\nIf graphics initialization failed, try starting with --software-rendering.",
                "DicodePing", 0x10);
        }
        catch { }
    }

    private static void ShowUnsupportedWindowsMessage()
    {
        try
        {
            _ = MessageBoxW(IntPtr.Zero,
                "نسخهٔ اصلی DicodePing به ویندوز ۱۰ یا جدیدتر نیاز دارد.\n" +
                "برای ویندوز ۷ یا ۸.۱، نسخهٔ Legacy portable ZIP را از صفحهٔ رسمی انتشارات دانلود کنید.\n\n" +
                "This modern DicodePing package requires Windows 10 or newer.\n" +
                "For Windows 7 or 8.1, download the DicodePing-windows-legacy portable ZIP from GitHub Releases.",
                "DicodePing", 0x30);
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);

    private static bool RequireAdministrator()
    {
        if (Utils.IsWindows())
        {
            if (Utils.IsAdministrator())
            {
                return true;
            }

            // Windows is elevated through the embedded requireAdministrator manifest. This
            // fallback also covers direct launches of an unpacked development binary.
            return ProcUtils.RebootAsAdmin();
        }

        // Opening a desktop window never requires root. TUN elevation is checked
        // when starting a tunnel, not before the UI or reports can be opened.
        Environment.SetEnvironmentVariable(Global.LocalAppData, "1");
        return true;
    }

    private static bool OnStartup(string[]? Args)
    {
        if (Utils.IsWindows())
        {
            var exePathKey = Utils.GetMd5(Utils.GetExePath());
            var rebootas = (Args ?? []).Any(t => t == Global.RebootAs);
            ProgramStarted = new EventWaitHandle(false, EventResetMode.AutoReset, exePathKey, out var bCreatedNew);
            if (!rebootas && !bCreatedNew)
            {
                ProgramStarted.Set();
                return false;
            }
        }
        else
        {
            // Retain the mutex for the entire process, including when the window is in the tray.
            _instanceMutex = new Mutex(true, "DicodePing.Desktop", out var bOnlyOneInstance);
            if (!bOnlyOneInstance)
            {
                return false;
            }
        }

        if (!AppManager.Instance.InitApp())
            throw new InvalidOperationException("Application configuration initialization failed.");

        AppManager.Instance.WindowDialog = new WindowDialog();
        return true;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(false);

    private static AppBuilder BuildAvaloniaApp(bool softwareRendering)
    {
        var builder = AppBuilder.Configure<App>()
           .UsePlatformDetect()
           //.WithInterFont()
           .WithFontByDefault()
#if DEBUG
           .WithDeveloperTools()
#endif
           .LogToTrace()
           .UseReactiveUI(_ => { });

        if (OperatingSystem.IsWindows() && softwareRendering)
        {
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface],
            });
        }

        if (OperatingSystem.IsMacOS())
        {
            var showInDock = Design.IsDesignMode || AppManager.Instance.Config.UiItem.MacOSShowInDock;
            builder = builder.With(new MacOSPlatformOptions { ShowInDock = showInDock });
        }

        return builder;
    }
}

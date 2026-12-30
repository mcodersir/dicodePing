using ServiceLib.Services;
using NativeWebView.Core;
using Avalonia.Threading;
using Avalonia.Layout;

namespace v2rayN.Desktop.Views;

public sealed class FoxBrowserWindow : Window
{
    public static void ConfigureSignInProxy(NativeWebView.Controls.NativeWebView web, string address)
    {
        web.InstanceConfiguration.EnvironmentOptions.Proxy = new NativeWebViewProxyOptions { Server = "http://" + address };
    }
    public FoxBrowserWindow()
    {
        FoxUi.BindFlowDirection(this);
        Title = FoxUi.T("ورود امن موزیلا", "Mozilla sign-in"); Width = 620; Height = 740; MinWidth = 320; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Opened += (_, _) =>
        {
            try
            {
                var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                if (screen is null) return;
                var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
                var maxW = Math.Max(MinWidth, (screen.WorkingArea.Width / scale) - 32);
                var maxH = Math.Max(MinHeight, (screen.WorkingArea.Height / scale) - 32);
                if (Width > maxW) Width = maxW;
                if (Height > maxH) Height = maxH;
                var area = screen.WorkingArea;
                var winW = (int)Math.Round(Width * scale);
                var winH = (int)Math.Round(Height * scale);
                var x = Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - winW));
                var y = Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - winH));
                Position = new PixelPoint(x, y);
            }
            catch { }
        };
        var cancellation = new CancellationTokenSource(); var nonce = Guid.NewGuid().ToString("N");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch };
        var bootstrapProgress = new ProgressBar
        {
            Name = "bootstrapProgressBar",
            Minimum = 0,
            Maximum = 100,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsVisible = false,
        };
        var retry = new Button { Content = FoxUi.T("تلاش دوباره", "Retry"), IsVisible = false };
        var openExternal = new Button { Content = FoxUi.T("باز کردن در مرورگر سیستم", "Open in system browser"), IsVisible = false };
        var installDeps = new Button { Content = FoxUi.T("نصب خودکار پیش‌نیازها", "Auto-Install Packages"), IsVisible = false };
        var manualInstall = new Button { Content = FoxUi.T("نصب با پنجرهٔ ویندوز", "Windows Wizard Install"), IsVisible = false };
        var close = new Button { Content = FoxUi.T("بازگشت", "Back") };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { installDeps, manualInstall, openExternal, retry, close } };
        var host = new Grid { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        var bar = new StackPanel { Margin = new Thickness(14, 10), Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Children = {
            new TextBlock { Text = "accounts.firefox.com", FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Stretch, TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = FoxUi.T("ورود، ساخت حساب و واردکردن کد تأیید را در صفحهٔ رسمی موزیلا کامل کنید.", "Complete sign-in, account creation and verification on Mozilla’s official page."), HorizontalAlignment = HorizontalAlignment.Stretch, TextWrapping = TextWrapping.Wrap },
            status, bootstrapProgress, actions } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(bar); Grid.SetRow(host, 1); layout.Children.Add(host); Content = layout;
        NativeWebView.Controls.NativeWebView? web = null; bool busy = false; bool initializing = false; bool disposed = false; bool browserReady = false; bool navigationFailed = false; bool attemptedWindowsBootstrap = false; (string Email, string Session)? pending = null;
        ServiceLib.Services.ProcessService? signInProxy = null;
        close.Click += (_, _) => Close();
        Closed += async (_, _) => { disposed = true; pending = null; cancellation.Cancel(); web?.Dispose(); if (signInProxy is not null) { await signInProxy.StopAsync(); signInProxy.Dispose(); } };
        void ReportBootstrapProgress(EmbeddedBrowserBootstrapProgress progress) => Dispatcher.UIThread.Post(() => {
            if (disposed) return;
            status.Text = progress.Message;
            var active = progress.Stage is "downloading" or "installing" or "verifying";
            bootstrapProgress.IsVisible = active;
            bootstrapProgress.IsIndeterminate = progress.IsIndeterminate;
            if (progress.Percent is double pct) bootstrapProgress.Value = pct;
        });
        manualInstall.Click += (_, _) => {
            if (EmbeddedBrowserBootstrapper.TryLaunchInteractiveWindowsInstaller(out _)) {
                status.Text = FoxUi.T(
                    "نصب‌کنندهٔ ویندوز باز شد. پس از پایان نصب، «تلاش دوباره» را بزنید.",
                    "Windows installer launched. Click Retry once installation finishes.");
                retry.IsVisible = true;
            }
        };
        installDeps.Click += async (_, _) => {
            if (busy || initializing || disposed) return;
            installDeps.IsEnabled = false; retry.IsEnabled = false;
            try {
                var ok = await EmbeddedBrowserBootstrapper.InstallLinuxDependenciesAsync(ReportBootstrapProgress, cancellation.Token);
                if (disposed) return;
                bootstrapProgress.IsVisible = false;
                if (ok) {
                    installDeps.IsVisible = false;
                    await InitializeBrowserAsync();
                } else {
                    status.Text = EmbeddedBrowserBootstrapper.GetFailureHint();
                    retry.IsVisible = true;
                }
            } catch (OperationCanceledException) { }
            finally { if (!disposed) { installDeps.IsEnabled = true; retry.IsEnabled = true; bootstrapProgress.IsVisible = false; } }
        };
        openExternal.Click += (_, _) =>
        {
            try { ProcUtils.ProcessStart(FoxBrowserProtocol.LoginUrl); } catch { }
            status.Text = FoxUi.T(
                "صفحهٔ رسمی موزیلا در مرورگر سیستم باز شد. پس از ورود، در صورت آماده شدن، دوباره تلاش کنید.",
                "Mozilla's official page was opened in your system browser. After signing in, click Retry if needed.");
        };
        retry.Click += async (_, _) => {
            if (busy || initializing || disposed) return;
            try {
                if (navigationFailed && web is not null) {
                    navigationFailed = false; retry.IsVisible = false; status.Text = "";
                    web.Navigate(FoxBrowserProtocol.LoginUrl);
                } else if (!browserReady) await InitializeBrowserAsync();
                else if (web is not null) await web.ExecuteScriptAsync("window.__dicodeFoxRetry && window.__dicodeFoxRetry()", cancellation.Token);
            } catch (OperationCanceledException) { }
            catch (Exception) {
                if (disposed) return;
                status.Text = FoxUi.T("مرورگر آمادهٔ ادامه نیست؛ دوباره تلاش کنید.", "The browser is not ready to continue. Try again.");
                retry.IsVisible = true;
            }
        };
        async Task InitializeBrowserAsync() {
            if (initializing || disposed) return;
            initializing = true;
            try {
                retry.IsVisible = false; installDeps.IsVisible = false; manualInstall.IsVisible = false; bootstrapProgress.IsVisible = false; browserReady = false; navigationFailed = false;
                if (OperatingSystem.IsWindows() && !EmbeddedBrowserBootstrapper.IsWindowsWebView2Installed() && !attemptedWindowsBootstrap) {
                    attemptedWindowsBootstrap = true;
                    var bootstrapped = await EmbeddedBrowserBootstrapper.EnsureWindowsWebView2Async(ReportBootstrapProgress, cancellation.Token);
                    if (disposed) return;
                    bootstrapProgress.IsVisible = false;
                    if (!bootstrapped) {
                        retry.IsVisible = true;
                        manualInstall.IsVisible = true;
                        return;
                    }
                }
                status.Text = FoxUi.T("در حال آماده‌سازی مرورگر امن…", "Preparing the secure browser…");
                web?.Dispose(); web = null; host.Children.Clear();
                if (signInProxy is not null) { await signInProxy.StopAsync(); signInProxy.Dispose(); signInProxy = null; }

                var proxy = await FoxAccounts.OpenSignInProxyAsync(cancellation.Token);
                signInProxy = proxy.Process;
                if (OperatingSystem.IsWindows()) NativeWebView.Platform.Windows.NativeWebViewPlatformWindowsModule.RegisterDefault();
                else if (OperatingSystem.IsMacOS()) NativeWebView.Platform.macOS.NativeWebViewPlatformMacOSModule.RegisterDefault();
                else NativeWebView.Platform.Linux.NativeWebViewPlatformLinuxModule.RegisterDefault();
                web = new NativeWebView.Controls.NativeWebView { IsDevToolsEnabled = false, IsContextMenuEnabled = false };
                web.InstanceConfiguration.ControllerOptions.IsInPrivateModeEnabled = true;
                web.InstanceConfiguration.ControllerOptions.IsPasswordAutosaveEnabled = false;
                web.InstanceConfiguration.ControllerOptions.IsGeneralAutofillEnabled = false;
                web.InstanceConfiguration.ControllerOptions.RedactNavigationDetails = true;
                var foxBrowserDataDir = Path.Combine(FoxAccounts.Folder, "Browser");
                Directory.CreateDirectory(foxBrowserDataDir);
                web.InstanceConfiguration.EnvironmentOptions.UserDataFolder = foxBrowserDataDir;
                ConfigureSignInProxy(web, proxy.Address);
                if (AppManager.Instance.Config?.GuiItem is { GpsSpoofingEnabled: true } gui)
                {
                    var coords = DesktopGpsSpoofingService.GetEffectiveCoordinates(AppManager.Instance.Config);
                    web.InstanceConfiguration.DocumentStartScripts.Add(new NativeWebViewDocumentStartScript(
                        DesktopGpsSpoofingService.BuildGeolocationOverrideScript(coords.Latitude, coords.Longitude, coords.AccuracyMeters),
                        NativeWebViewScriptFrameScope.MainFrame));
                }
                web.InstanceConfiguration.DocumentStartScripts.Add(new NativeWebViewDocumentStartScript(FoxBrowserProtocol.Script(nonce), NativeWebViewScriptFrameScope.MainFrame));
                void AttachHandlers(NativeWebView.Controls.NativeWebView target)
                {
                    target.NavigationStarted += (_, e) => { if (!FoxBrowserProtocol.IsAllowedNavigation(e.Uri?.ToString())) e.Cancel = true; };
                    target.NavigationCompleted += (_, e) => {
                        Dispatcher.UIThread.Post(() => {
                            if (disposed) return;
                            if (e.IsSuccess) {
                                if (navigationFailed) {
                                    navigationFailed = false; retry.IsVisible = false; status.Text = "";
                                }
                                return;
                            }
                            navigationFailed = true; retry.IsVisible = true;
                            status.Text = FoxUi.T("صفحهٔ موزیلا بارگذاری نشد. اتصال را بررسی کنید و تلاش دوباره را بزنید.", "Mozilla's page could not load. Check the connection and retry.");
                        });
                    };
                    target.NewWindowRequested += (_, e) => { e.Handled = true; if (FoxBrowserProtocol.IsAllowedNavigation(e.Uri?.ToString())) target.Navigate(e.Uri!.ToString()); };
                    target.WebMessageReceived += (_, e) => Dispatcher.UIThread.Post(async () => {
                        if (disposed) return;
                        string? payload = e.Message ?? e.Json;
                        // WebView2 reports a JS string as JSON; decode once, never log it.
                        if (payload?.StartsWith('"') == true) { try { payload = System.Text.Json.JsonSerializer.Deserialize<string>(payload); } catch { return; } }
                        var captured = FoxBrowserProtocol.ParsePending(target.CurrentUrl?.ToString(), payload, nonce);
                        if (captured is not null) { pending = captured; return; }
                        if (FoxBrowserProtocol.IsReady(target.CurrentUrl?.ToString(), payload, nonce)) {
                            if (pending is not null) {
                                var restore = "window.__dicodeFoxRestore && window.__dicodeFoxRestore(" + System.Text.Json.JsonSerializer.Serialize(pending.Value.Session) + "," + System.Text.Json.JsonSerializer.Serialize(pending.Value.Email) + ")";
                                try { await target.ExecuteScriptAsync(restore, cancellation.Token); } catch (OperationCanceledException) { }
                                catch (Exception) { status.Text = FoxUi.T("صفحهٔ ورود آمادهٔ ادامه نیست؛ دوباره تلاش کنید.", "The sign-in page is not ready to continue. Retry."); retry.IsVisible = true; }
                            }
                            return;
                        }
                        if (FoxBrowserProtocol.IsProgress(target.CurrentUrl?.ToString(), payload, nonce)) {
                            status.Text = FoxUi.T("در حال دریافت مجوز حساب از موزیلا…", "Requesting the account grant from Mozilla…");
                            return;
                        }
                        if (FoxBrowserProtocol.ParseError(target.CurrentUrl?.ToString(), payload, nonce) is string code) {
                            status.Text = code == "session_unconfirmed"
                                ? FoxUi.T("کد ایمیل یا تأیید دومرحله‌ای را در همین صفحه کامل کنید.", "Complete email or two-factor verification on this page.")
                                : code == "verification_required"
                                ? FoxUi.T("موزیلا درخواست توکن این مرورگر را رد کرد. نشست ذخیره نشد؛ پس از رفع بررسی امنیتی، تلاش دوباره را بزنید.", "Mozilla refused this browser's token request. No session was saved. Complete its security check, then retry.")
                                : FoxUi.T("تبادل توکن مرورگر کامل نشد؛ اتصال را بررسی کنید و دوباره تلاش کنید.", "Browser token exchange did not complete. Check the connection and retry.");
                            retry.IsVisible = true; return;
                        }
                        if (busy) return;
                        var session = FoxBrowserProtocol.Parse(target.CurrentUrl?.ToString(), payload, nonce);
                        var grant = FoxBrowserProtocol.ParseGrant(target.CurrentUrl?.ToString(), payload, nonce);
                        if (session is null && grant is null) return;
                        busy = true; retry.IsVisible = false; close.IsEnabled = true;
                        status.Text = FoxUi.T("در حال تأیید نشست امن…", "Verifying account session…");
                        try {
                            var account = grant is not null
                                ? await FoxAccounts.CompleteBrowserGrantAsync(grant, cancellation.Token)
                                : await FoxAccounts.CompleteBrowserLoginAsync(session!.Value.Email, session.Value.Session, cancellation.Token);
                            if (!disposed) Close(account);
                        } catch (OperationCanceledException) { }
                        catch (Exception error) {
                            if (!disposed) {
                                status.Text = error is FoxException f && f.Code == "session_unconfirmed" ? FoxUi.T("تأیید ایمیل یا ورود دومرحله‌ای را در همین صفحه کامل کنید.", "Complete email or two-factor verification on this page.") : FoxUi.Error(error);
                                retry.IsVisible = error is not FoxException { Code: "vault_unreadable" };
                                try { await target.ExecuteScriptAsync("window.__dicodeFoxWaiting && window.__dicodeFoxWaiting()", cancellation.Token); } catch (Exception) { }
                            }
                        } finally { busy = false; close.IsEnabled = true; }
                    });
                }
                AttachHandlers(web);
                host.Children.Add(web);
                try
                {
                    await web.InitializeAsync(cancellation.Token);
                }
                catch (Exception macEx) when (OperatingSystem.IsMacOS())
                {
                    // Older macOS versions (<14) do not support WKWebsiteDataStore proxyConfigurations or custom data stores.
                    Logging.SaveLog("Fox browser macOS initialization failed, retrying with minimal WKWebView config", macEx);
                    web.Dispose();
                    host.Children.Clear();
                    web = new NativeWebView.Controls.NativeWebView { IsDevToolsEnabled = false, IsContextMenuEnabled = false };
                    web.InstanceConfiguration.ControllerOptions.IsInPrivateModeEnabled = true;
                    web.InstanceConfiguration.ControllerOptions.IsPasswordAutosaveEnabled = false;
                    web.InstanceConfiguration.ControllerOptions.IsGeneralAutofillEnabled = false;
                    web.InstanceConfiguration.ControllerOptions.RedactNavigationDetails = true;
                    web.InstanceConfiguration.DocumentStartScripts.Add(new NativeWebViewDocumentStartScript(FoxBrowserProtocol.Script(nonce), NativeWebViewScriptFrameScope.MainFrame));
                    AttachHandlers(web);
                    host.Children.Add(web);
                    await web.InitializeAsync(cancellation.Token);
                }
                browserReady = true; status.Text = "";
                web.SetUserAgent("Mozilla/5.0 (X11; Linux x86_64; rv:158.0) Gecko/20100101 Firefox/158.0");
                web.Navigate(FoxBrowserProtocol.LoginUrl);
            } catch (OperationCanceledException) { }
            catch (Exception error) {
                if (disposed) return;
                Logging.SaveLog("Fox browser initialization", error);
                if (OperatingSystem.IsWindows() && !attemptedWindowsBootstrap) {
                    attemptedWindowsBootstrap = true;
                    initializing = false;
                    var installed = await EmbeddedBrowserBootstrapper.EnsureWindowsWebView2Async(ReportBootstrapProgress, cancellation.Token);
                    if (disposed) return;
                    bootstrapProgress.IsVisible = false;
                    if (installed) {
                        await InitializeBrowserAsync();
                        return;
                    }
                    manualInstall.IsVisible = true;
                }
                bootstrapProgress.IsVisible = false;
                browserReady = false; retry.IsVisible = true; openExternal.IsVisible = true;
                if (OperatingSystem.IsLinux()) installDeps.IsVisible = true;
                if (OperatingSystem.IsWindows()) manualInstall.IsVisible = true;
                if (string.IsNullOrWhiteSpace(status.Text) || status.Text == FoxUi.T("در حال آماده‌سازی مرورگر امن…", "Preparing the secure browser…"))
                    status.Text = EmbeddedBrowserBootstrapper.GetFailureHint();
            } finally { initializing = false; }
        }
        Opened += async (_, _) => await InitializeBrowserAsync();
    }
}

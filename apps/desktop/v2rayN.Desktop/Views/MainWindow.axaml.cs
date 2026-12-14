using Avalonia.Controls.Notifications;
using DialogHostAvalonia;
using ServiceLib.Services;
using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;

namespace v2rayN.Desktop.Views;

public partial class MainWindow : WindowBase<MainWindowViewModel>
{
    private async void OpenEntryHop(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null) await new EntryHopWindow(ViewModel).ShowDialog(this);
    }

    private async void OpenServerPool(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null) await new ServerPoolWindow(ViewModel).ShowDialog(this);
    }

    private static Config _config;
    private readonly SingleReplaceableDisposable _layoutBindingsDisposable = new();
    private readonly WindowNotificationManager? _manager;
    private CheckUpdateView? _checkUpdateView;
    private ConnectionModulesView? _connectionModules;
    private BackupAndRestoreView? _backupAndRestoreView;
    private bool _blCloseByUser = false;
    private bool _dicodePingStartupScheduled;
    private CancellationTokenSource? _startupCts;

    private async void OpenXDriveEditor(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null && await AppManager.Instance.WindowDialog.ShowDialogAsync(new XDriveEditorViewModel()) is true)
            await ViewModel.ProfilesViewModel.RefreshServers();
    }

    private async void OpenFox(object? sender, RoutedEventArgs e) { if (ViewModel is not null) await new FoxWindow(ViewModel).ShowDialog(this); }

    private async void OpenNativeMethods(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null) await new NativeMethodsWindow(ViewModel).ShowDialog(this);
    }

    public MainWindow()
    {
        InitializeComponent();
        var connectionMethods = FoxUi.T("روش‌های اتصال", "Connection methods");
        btnNativeMethods.Content = new TextBlock
        {
            Text = connectionMethods,
            FlowDirection = connectionMethods == "Connection methods" ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Start,
            TextWrapping = TextWrapping.Wrap,
        };
        SizeChanged += (_, e) => {
            var compact = e.NewSize.Width < 900;
            brandWords.IsVisible = !compact;
            updateLabel.IsVisible = !compact;
            poolLabel.IsVisible = !compact;
            refreshLabel.IsVisible = !compact;
            mainHeader.Margin = compact ? new Thickness(6, 8, 6, 6) : new Thickness(16, 14, 16, 8);
            Classes.Set("compact", compact);
            navRail.Width = compact ? 48 : 196;
            mainHeader.MaxHeight = Math.Clamp(e.NewSize.Height * 0.53, 185, 225);
            mainBody.Margin = compact ? new Thickness(6,0,6,6) : new Thickness(16,0,16,16);
            pageHost.Margin = compact ? new Thickness(6,0,0,0) : new Thickness(14,0,0,0);
            navRail.Padding = compact ? new Thickness(4) : new Thickness(8);
            UpdateNotificationClearance();
        };
        txtAboutVersion.Text = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? string.Empty;

        // Sidebar navigation: IsCheckedChanged switches pages, Click also re-shows the
        // active page so a misclick can never leave the window unresponsive.
        navHome.IsCheckedChanged += Nav_Checked;
        navHome.Click += Nav_Click;
        navProfiles.IsCheckedChanged += Nav_Checked;
        navProfiles.Click += Nav_Click;
        navProxies.IsCheckedChanged += Nav_Checked;
        navProxies.Click += Nav_Click;
        navModules.IsCheckedChanged += Nav_Checked;
        navModules.Click += Nav_Click;
        navModulesLabel.Text = FoxUi.T("ماژول‌ها", "Modules");
        ToolTip.SetTip(navModules, navModulesLabel.Text);
        Avalonia.Automation.AutomationProperties.SetName(navModules, navModulesLabel.Text);
        navSettings.IsCheckedChanged += Nav_Checked;
        navSettings.Click += Nav_Click;
        navReports.IsCheckedChanged += Nav_Checked;
        navReports.Click += Nav_Click;
        navAbout.IsCheckedChanged += Nav_Checked;
        navAbout.Click += Nav_Click;

        // Settings page embeds the sanctions editor; give it its own view model.
        embeddedOptionSetting.Applied += ApplyEmbeddedSettings;
        embeddedDNSSetting.Applied += ApplyEmbeddedSettings;
        embeddedDomainFilterSetting.Applied += ApplyEmbeddedSettings;
        embeddedBackup.ViewModel = new BackupAndRestoreViewModel();
        sanctionsSettingsView.DataContext ??= new SanctionsServicesViewModel();

        settingsSimpleMode.Content = FoxUi.T("تنظیمات ساده", "Basic settings");
        settingsAdvancedMode.Content = FoxUi.T("تنظیمات پیشرفته", "Advanced settings");
        settingsBack.Content = FoxUi.T("بازگشت به دسته‌ها", "Back to categories");
        proxyUnavailableTitle.Text = FoxUi.T("گروه‌های پروکسی در این اتصال در دسترس نیستند", "Proxy groups are not available for this connection");
        proxyUnavailableDetails.Text = FoxUi.T("برای انتخاب پروکسی داخل یک گروه، با هستهٔ sing-box یا Mihomo متصل شوید. مسیر اتصال فعلی را می‌توانید از پروفایل‌ها مدیریت کنید.",
            "Connect through sing-box or Mihomo to select proxies in a group. Use Profiles to manage your current route.");
        menuOptionSetting.Click += (_, _) => OpenSettingsTab(0);
        menuRoutingSetting.Click += (_, _) => OpenSettingsTab(2);
        menuDNSSetting.Click += (_, _) => OpenSettingsTab(4);
        _config = AppManager.Instance.Config;
        _connectionModules = new ConnectionModulesView(_config, simpleAutoCheck, simpleAutoCheckDetails);
        modulesHost.Content = _connectionModules;
        _manager = new WindowNotificationManager(TopLevel.GetTopLevel(this))
        {
            MaxItems = 3,
            Position = FlowDirection == FlowDirection.RightToLeft ? NotificationPosition.TopLeft : NotificationPosition.TopRight,
            FlowDirection = FlowDirection,
            Margin = new Avalonia.Thickness(20, 82, 20, 20),
            ClipToBounds = true,
        };
        mainHeader.SizeChanged += (_, _) => UpdateNotificationClearance();
        Opened += (_, _) => UpdateNotificationClearance();
        this.GetObservable(FlowDirectionProperty).Subscribe(flow =>
        {
            if (_manager is null) return;
            _manager.FlowDirection = flow;
            _manager.Position = flow == FlowDirection.RightToLeft ? NotificationPosition.TopLeft : NotificationPosition.TopRight;
            UpdateNotificationClearance();
        });

        KeyDown += MainWindow_KeyDown;
        Closed += (_, _) => _startupCts?.Cancel();
        menuSettingsSetUWP.Click += MenuSettingsSetUWP_Click;
        menuCheckUpdate.Click += MenuCheckUpdate_Click;
        btnNewUpdate.Click += MenuCheckUpdate_Click;
        menuBackupAndRestore.Click += MenuBackupAndRestore_Click;
        menuViewLog.Click += async (_, _) => await DialogHost.Show(new MsgView { DataContext = ViewModel?.MsgViewModel });
        menuClose.Click += MenuClose_Click;

        conTheme.Content ??= new ThemeSettingView();

        this.WhenActivated(disposables =>
        {
            if (ViewModel is null) return;
            embeddedUpdates.ViewModel = ViewModel.CheckUpdateViewModel;
            //servers
            this.BindCommand(ViewModel, vm => vm.AddVmessServerCmd, v => v.menuAddVmessServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddVlessServerCmd, v => v.menuAddVlessServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddShadowsocksServerCmd, v => v.menuAddShadowsocksServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddSocksServerCmd, v => v.menuAddSocksServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddHttpServerCmd, v => v.menuAddHttpServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddTrojanServerCmd, v => v.menuAddTrojanServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddHysteria2ServerCmd, v => v.menuAddHysteria2Server).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddTuicServerCmd, v => v.menuAddTuicServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddWireguardServerCmd, v => v.menuAddWireguardServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddAnytlsServerCmd, v => v.menuAddAnytlsServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddNaiveServerCmd, v => v.menuAddNaiveServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddCustomServerCmd, v => v.menuAddCustomServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddCustomOutboundServerCmd, v => v.menuAddCustomOutboundServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddPolicyGroupServerCmd, v => v.menuAddPolicyGroupServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddProxyChainServerCmd, v => v.menuAddProxyChainServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddProxyChainServerCmd, v => v.btnProxyChain).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaClipboardCmd, v => v.menuAddServerViaClipboard).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaScanCmd, v => v.menuAddServerViaScan).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaImageCmd, v => v.menuAddServerViaImage).DisposeWith(disposables);

            //sub
            this.BindCommand(ViewModel, vm => vm.SubUpdateCmd, v => v.menuSubUpdate).DisposeWith(disposables);

            //setting
            this.BindCommand(ViewModel, vm => vm.FullConfigTemplateCmd, v => v.menuFullConfigTemplate).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GlobalHotkeySettingCmd, v => v.menuGlobalHotkeySetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RebootAsAdminCmd, v => v.menuRebootAsAdmin).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ClearServerStatisticsCmd, v => v.menuClearServerStatistics).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OpenTheFileLocationCmd, v => v.menuOpenTheFileLocation).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetDefaultCmd, v => v.menuRegionalPresetsDefault).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetRussiaCmd, v => v.menuRegionalPresetsRussia).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetIranCmd, v => v.menuRegionalPresetsIran).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.ReloadCmd, v => v.menuReload).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BlReloadEnabled, v => v.menuReload.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BlNewUpdate, v => v.btnNewUpdate.IsVisible).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.StatusBarViewModel, v => v.contentStatusBarView.Content).DisposeWith(disposables);

            _layoutBindingsDisposable.DisposeWith(disposables);

            this.WhenAnyValue(v => v.ViewModel.MainGirdOrientation)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(UpdateLayout)
                .DisposeWith(disposables);

            ViewModel.ReadTextFromClipboardInteraction.RegisterHandler(async interaction =>
            {
                var result = await AvaUtils.GetClipboardData(this);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ScanScreenInteraction.RegisterHandler(async interaction =>
            {
                ShowHideWindow(false);
                await Task.Delay(200);
                var result = QRCodeAvaloniaUtils.CaptureScreen();
                ShowHideWindow(true);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.BrowseImageFileInteraction.RegisterHandler(async interaction =>
            {
                var result = await UI.OpenFileDialog(null);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ShowHideWindowInteraction.RegisterHandler(interaction =>
            {
                ShowHideWindow(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.SendSnackMsgRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(async content => await DelegateSnackMsg(content))
              .DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);

            AppEvents.ShutdownRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(Shutdown)
              .DisposeWith(disposables);

            AppEvents.OpenCoreUpdatesInModulesRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(async _ => await OpenCoreUpdatesInModulesAsync())
              .DisposeWith(disposables);

            AppEvents.CoreUpdatesAvailableNotified
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(async names => await ShowCoreUpdateAvailableModalAsync(names))
              .DisposeWith(disposables);
        });

        if (Utils.IsWindows())
        {
            Title = $"{Utils.GetVersion()} - {(Utils.IsAdministrator() ? ResUI.RunAsAdmin : ResUI.NotRunAsAdmin)}";

            if (!Design.IsDesignMode)
            {
                if (Program.ProgramStarted is not null)
                    ThreadPool.RegisterWaitForSingleObject(Program.ProgramStarted, OnProgramStarted, null, -1, false);
                HotkeyManager.Instance.Init(_config, OnHotkeyHandler);
            }
        }
        else
        {
            Title = $"{Utils.GetVersion()}";
            menuAddServerViaScan.IsVisible = false;
        }

        if (_config.UiItem.AutoHideStartup && Utils.IsWindows())
        {
            WindowState = WindowState.Minimized;
        }

        Opened += async (_, _) =>
        {
            if (!_config.UiItem.AutoHideStartup && !Design.IsDesignMode)
                await WhatsNewWindow.ShowIfNeededAsync(this, _config);
        };

    }

    #region Event

    private void Nav_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string page, IsChecked: true })
        {
            ShowPage(page);
        }
    }

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string page, IsChecked: true })
        {
            ShowPage(page);
        }
    }

    private void OpenTelegramChannel(object? sender, RoutedEventArgs e)
    {
        ProcUtils.ProcessStart("https://t.me/dicodeping");
    }

    private void ShowPage(string page)
    {
        if (_config is not null) _config.UiItem.DesktopPage = page;
        var target = page switch
        {
            "profiles" => pageProfiles,
            "proxies" => pageProxies,
            "modules" => pageModules,
            "settings" => pageSettings,
            "reports" => pageReports,
            "about" => pageAbout,
            _ => pageHome,
        };

        var reopenSimple = target == pageSettings && !pageSettings.IsVisible &&
            settingsModeNav.IsVisible && simpleAutoCheckSettings.IsVisible;
        pageHome.IsVisible = target == pageHome;
        pageProfiles.IsVisible = target == pageProfiles;
        pageProxies.IsVisible = target == pageProxies;
        pageModules.IsVisible = target == pageModules;
        pageSettings.IsVisible = target == pageSettings;
        pageReports.IsVisible = target == pageReports;
        pageAbout.IsVisible = target == pageAbout;
        if (reopenSimple && _connectionModules is { } modules) _ = modules.RefreshForBasicSettingsAsync();

        // Subtle slide-fade so navigation feels alive without being loud.
        target.Opacity = 0;
        target.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(10px)");
        Dispatcher.UIThread.Post(() =>
        {
            target.Opacity = 1;
            target.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(0px)");
        }, DispatcherPriority.Loaded);
    }

    private void OnProgramStarted(object state, bool timeout)
    {
        Dispatcher.UIThread.Post(() =>
                ShowHideWindow(true),
            DispatcherPriority.Default);
    }

    private void UpdateNotificationClearance()
    {
        if (_manager is null) return;
        var bottom = mainHeader.Bounds.Bottom;
        var top = double.IsFinite(bottom) && bottom > 0 ? Math.Max(82, bottom + 12) : 82;
        _manager.Margin = new Thickness(20, top, 20, 20);
    }

    private Task DelegateSnackMsg(UserNotice notice)
    {
        var type = notice.Severity switch
        {
            NoticeSeverity.Success => NotificationType.Success,
            NoticeSeverity.Warning => NotificationType.Warning,
            NoticeSeverity.Error => NotificationType.Error,
            _ => NotificationType.Information,
        };
        var hostWidth = double.IsFinite(Bounds.Width) && Bounds.Width > 0
            ? Bounds.Width
            : (double.IsFinite(Width) && Width > 0 ? Width : 600);
        var width = Math.Clamp(hostWidth - 56, 168, 320);
        if (_manager is not null)
        {
            _manager.FlowDirection = FlowDirection;
            _manager.Position = FlowDirection == FlowDirection.RightToLeft ? NotificationPosition.TopLeft : NotificationPosition.TopRight;
            UpdateNotificationClearance();
        }
        _manager?.Show(GlassNoticeContent.Create(notice.Content, type, width, FlowDirection), type,
            TimeSpan.FromSeconds(type is NotificationType.Error or NotificationType.Warning ? 8 : 5),
            null, null, null);
        return Task.CompletedTask;
    }

    private void OnHotkeyHandler(EGlobalHotkey e)
    {
        switch (e)
        {
            case EGlobalHotkey.ShowForm:
                Dispatcher.UIThread.Post(() => ShowHideWindow(null));
                break;

            case EGlobalHotkey.SystemProxyClear:
            case EGlobalHotkey.SystemProxySet:
            case EGlobalHotkey.SystemProxyUnchanged:
            case EGlobalHotkey.SystemProxyPac:
                AppEvents.SysProxyChangeRequested.Publish((ESysProxyType)((int)e - 1));
                break;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_blCloseByUser)
        {
            return;
        }

        try
        {
            Logging.SaveLog("OnClosing -> " + e.CloseReason.ToString());

            switch (e.CloseReason)
            {
                case WindowCloseReason.OwnerWindowClosing or WindowCloseReason.WindowClosing:
                    e.Cancel = true;
                    ShowHideWindow(false);
                    break;

                case WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown:
                    await AppManager.Instance.AppExitAsync(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("OnClosing", ex);
        }

        base.OnClosing(e);
    }

    private async void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.V:
                    await AddServerViaClipboardAsync();
                    break;

                case Key.S:
                    await ScanScreenTaskAsync();
                    break;
            }
        }
        else
        {
            if (e.Key == Key.F5)
            {
                ViewModel?.Reload();
            }
        }
    }

    private void MenuSettingsSetUWP_Click(object? sender, RoutedEventArgs e)
    {
        ProcUtils.ProcessStart(Utils.GetBinPath("EnableLoopback.exe"));
    }

    public async Task AddServerViaClipboardAsync()
    {
        var clipboardData = await AvaUtils.GetClipboardData(this);
        if (clipboardData.IsNotEmpty() && ViewModel != null)
        {
            await ViewModel.AddServerViaClipboardAsync(clipboardData);
        }
    }

    public async Task ScanScreenTaskAsync()
    {
        ShowHideWindow(false);

        await Task.Delay(200);

        var bytes = QRCodeAvaloniaUtils.CaptureScreen();
        if (bytes != null && ViewModel != null)
        {
            await ViewModel.ScanScreenResult(bytes);
        }

        ShowHideWindow(true);
    }

    private bool _coreUpdateModalShown;

    internal async Task PromptStartupUpdateAsync()
    {
        try
        {
            var service = new ServiceLib.Services.UpdateService(_config, (_, _) => Task.CompletedTask);
            var release = await service.CheckHasUpdateOnly(ECoreType.v2rayN, false);
            if (release.Success && IsVisible)
            {
                var message = FoxUi.T(
                    $"نسخهٔ {release.Version} آمادهٔ دریافت است. صفحهٔ بروزرسانی باز شود؟",
                    $"Version {release.Version} is ready to download. Open the update page?");
                if (await UI.ShowYesNo(message) == ButtonResult.Yes && IsVisible)
                {
                    MenuCheckUpdate_Click(this, new RoutedEventArgs());
                    return;
                }
            }

            if (!IsVisible || _coreUpdateModalShown)
                return;

            var store = new CoreStoreUpdateService();
            var items = await store.InspectAllAsync(_config, checkRemote: true, _config.CheckUpdateItem.CheckPreReleaseUpdate, CancellationToken.None);
            var geoItem = items.FirstOrDefault(x => x.IsGeo);
            if (geoItem is { State: CoreStoreState.UpdateAvailable or CoreStoreState.NotInstalled } && _config.GuiItem.AutoUpdateInterval > 0)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await new ServiceLib.Services.UpdateService(_config, (_, _) => Task.CompletedTask).UpdateGeoFileAll();
                        CoreStoreUpdateService.RecordGeoVersionStamp(geoItem.LatestVersion);
                    }
                    catch (Exception ex)
                    {
                        Logging.SaveLog("Background geo update failed", ex);
                    }
                });
            }
            var updates = items
                .Where(x => !x.IsGeo && x.State == CoreStoreState.UpdateAvailable)
                .Select(x => FoxUi.T($"{x.TitleFa} ({x.InstalledVersion} ← {x.LatestVersion})", $"{x.TitleEn} ({x.InstalledVersion} → {x.LatestVersion})"))
                .ToList();
            if (updates.Count > 0 && IsVisible)
            {
                await ShowCoreUpdateAvailableModalAsync(updates);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Startup release check failed", ex);
        }
    }

    private async Task ShowCoreUpdateAvailableModalAsync(IReadOnlyList<string> updates)
    {
        if (_coreUpdateModalShown || updates.Count == 0 || !IsVisible)
            return;
        _coreUpdateModalShown = true;

        var list = string.Join("\n• ", updates);
        var message = FoxUi.T(
            $"بروزرسانی مستقل برای این هسته‌ها و قوانین بدون نیاز به دانلود دوبارهٔ کل برنامه آماده است:\n• {list}\n\nبه بخش بروزرسانی هسته‌ها در ماژول‌ها برویم؟",
            $"Independent updates are available without redownloading the whole app:\n• {list}\n\nOpen Core Updates inside Modules?");

        if (await UI.ShowYesNo(message) == ButtonResult.Yes && IsVisible)
        {
            await OpenCoreUpdatesInModulesAsync();
        }
    }

    private async Task OpenCoreUpdatesInModulesAsync()
    {
        if (DialogHost.IsDialogOpen(null))
        {
            DialogHost.Close(null);
        }
        navModules.IsChecked = true;
        ShowPage("modules");
        if (_connectionModules is { } modules)
        {
            await modules.OpenCoreUpdatesSectionAsync();
        }
    }

    private void MenuCheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        _checkUpdateView ??= new CheckUpdateView();
        _checkUpdateView.ViewModel = ViewModel?.CheckUpdateViewModel;
        DialogHost.Show(_checkUpdateView);

        AppEvents.HasUpdateNotified.Publish(false);
    }

    private void MenuBackupAndRestore_Click(object? sender, RoutedEventArgs e)
    {
        _backupAndRestoreView ??= new BackupAndRestoreView();
        _backupAndRestoreView.ViewModel = ViewModel?.BackupAndRestoreViewModel;
        DialogHost.Show(_backupAndRestoreView);
    }

    private async void MenuClose_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (await UI.ShowYesNo(ResUI.menuExitTips) != ButtonResult.Yes)
            {
                return;
            }

            _blCloseByUser = true;
            StorageUI();

            await AppManager.Instance.AppExitAsync(true);
        }
        catch
        {
            // Ignore
        }
    }

    private void Shutdown(bool obj)
    {
        if (obj is bool b && _blCloseByUser == false)
        {
            _blCloseByUser = b;
        }
        StorageUI();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            HotkeyManager.Instance.Dispose();
            desktop.Shutdown();
        }
    }

    #endregion Event

    #region UI

    public void ShowHideWindow(bool? blShow)
    {
        var bl = blShow ??
                    (Utils.IsLinux() || Utils.IsMacOS()
                    ? (!AppManager.Instance.ShowInTaskbar ^ (WindowState == WindowState.Minimized))
                    : !AppManager.Instance.ShowInTaskbar);
        if (bl)
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Focus();
        }
        else
        {
            if (ShouldMinimizeInsteadOfHideOnLinux())
            {
                WindowState = WindowState.Minimized;
                return;
            }

            foreach (var ownedWindow in OwnedWindows)
            {
                ownedWindow.Close();
            }
            Hide();
        }

        AppManager.Instance.ShowInTaskbar = bl;
    }

    private bool ShouldMinimizeInsteadOfHideOnLinux()
    {
        if (!Utils.IsLinux())
            return false;

        if (_config.UiItem.Hide2TrayWhenClose == false)
            return true;

        var hasActiveTray = Application.Current is { } app
            && TrayIcon.GetIcons(app)?.Any(icon => icon.IsVisible) == true;
        if (!hasActiveTray)
            return true;

        var isHyprland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE"));
        if (isHyprland)
            return true;

        return false;
    }

    protected override void OnLoaded(object? sender, RoutedEventArgs e)
    {
        base.OnLoaded(sender, e);
        if (_config.UiItem.AutoHideStartup)
        {
            ShowHideWindow(false);
        }
        RestoreUI();
        if (!_dicodePingStartupScheduled && ViewModel != null)
        {
            _dicodePingStartupScheduled = true;
            _ = RunDicodePingStartupAsync();
        }
    }

    private async Task ShowTelegramChannelPromptAsync()
    {
        try
        {
            var promptFile = Utils.GetConfigPath("dicodeping-channel-prompt.txt");
            var count = File.Exists(promptFile) && int.TryParse(await File.ReadAllTextAsync(promptFile), out var saved)
                ? saved : 0;
            if (count >= 3)
            {
                return;
            }
            await File.WriteAllTextAsync(promptFile, (count + 1).ToString());
            if (await UI.ShowYesNo(ResUI.DicodeJoinTelegramPrompt) == ButtonResult.Yes)
            {
                ProcUtils.ProcessStart("https://t.me/dicodeping");
            }
        }
        catch
        {
            // A non-essential welcome prompt must never prevent startup.
        }
    }

    private void SkipPreparation(object? sender, RoutedEventArgs e) => _startupCts?.Cancel();

    private async Task RunDicodePingStartupAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(70));
        _startupCts = cts;
        var requestVersion = ViewModel.ProfilesViewModel.ConnectionRequestVersion;
        try
        {
            await ViewModel.ProfilesViewModel.RefreshSubscriptions();
            await ViewModel.ProfilesViewModel.RefreshServersBiz();
            var primary = (await AppManager.Instance.SubItems())?.FirstOrDefault(item =>
                string.Equals(item.Url, DicodePingBootstrap.DefaultSubscriptionUrl, StringComparison.OrdinalIgnoreCase));
            if (!DicodePingBootstrap.ShouldPrepare(_config, primary)) return;
            ViewModel.IsPreparing = true;
            ViewModel.PreparationStatus = ResUI.DicodeRefreshRunning;
            ViewModel.IsPreparationRefreshing = true;
            await Task.Run(() => SubscriptionHandler.UpdateProcess(_config, primary!.Id, false,
                (_, message) => { Dispatcher.UIThread.Post(() => ViewModel.PreparationStatus = message); return Task.CompletedTask; }, cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            if ((await AppManager.Instance.ProfileItems(primary!.Id) ?? []).Count == 0)
                NoticeManager.Instance.SendMessageAndEnqueue(ResUI.DicodePrimaryEmpty);
            ViewModel.IsPreparationRefreshing = false;
            _config.SubIndexId = primary!.Id;
            await ViewModel.ProfilesViewModel.RefreshSubscriptions();
            await ViewModel.ProfilesViewModel.RefreshServersBiz();
            var profiles = (await AppManager.Instance.ProfileItems(primary.Id) ?? []).Take(90).ToList();
            if (profiles.Count == 0) return;
            ProfileItem? best = null;
            // Stop at the first working batch; never wait for all subscriptions or locations.
            foreach (var batch in profiles.Chunk(15)) {
                ViewModel.PreparationStatus = ResUI.DicodeProbeLatency;
                var delays = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
                await ViewModel.ProfilesViewModel.ServerSpeedtest(ESpeedActionType.FastRealping, batch, cts.Token,
                    (id, latency) => delays[id] = latency);
                best = batch.Where(x => delays.GetValueOrDefault(x.IndexId) > 0).OrderBy(x => delays[x.IndexId]).FirstOrDefault();
                if (best is not null || cts.IsCancellationRequested) break;
            }
            await ViewModel.ProfilesViewModel.RefreshServersBiz();
            if (best is not null && !CoreManager.Instance.IsRunning && ViewModel.ProfilesViewModel.IsConnectionRequestCurrent(requestVersion))
                await ViewModel.ConnectPoolProfileAsync(best.IndexId, CancellationToken.None, requestVersion);
            await ViewModel.StatusBarViewModel.RefreshServersBiz();
        }
        catch (OperationCanceledException) { await ViewModel.ProfilesViewModel.StopDiagnosticsAsync(); }
        catch (Exception ex) { Logging.SaveLog("DicodePingStartup", ex); }
        finally
        {
            ViewModel.IsPreparing = false;
            ViewModel.IsPreparationRefreshing = false;
            _startupCts = null;
        }
    }

    private void RestoreUI()
    {
        if (_config.UiItem.DesktopPage == "modules") navModules.IsChecked = true;
        ShowPage(_config.UiItem.DesktopPage);
    }

    private void StorageUI()
    {
        ConfigHandler.SaveWindowSizeItem(_config, GetType().Name, Width, Height);
        _ = ConfigHandler.SaveConfig(_config);

    }

    private void UpdateLayout(EGirdOrientation orientation)
    {
        var currentLayoutDisposables = new MultipleDisposable();
        _layoutBindingsDisposable.Create(currentLayoutDisposables);

        this.OneWayBind(ViewModel, vm => vm.ProfilesViewModel, v => v.tabProfiles.Content).DisposeWith(currentLayoutDisposables);
        this.OneWayBind(ViewModel, vm => vm.ClashProxiesViewModel, v => v.tabProxies.Content).DisposeWith(currentLayoutDisposables);
        this.OneWayBind(ViewModel, vm => vm.MsgViewModel, v => v.tabReports.Content).DisposeWith(currentLayoutDisposables);
    }

    private void MenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item)
        {
            ProcUtils.ProcessStart(item.Tag?.ToString());
        }
    }

    #endregion UI
    private void OpenProxiesProfiles(object? sender, RoutedEventArgs args)
    {
        navProfiles.IsChecked = true;
        if (!pageProfiles.IsVisible) ShowPage("profiles");
    }

    private void ShowSettingsMenu(object? sender, RoutedEventArgs args)
    {
        settingsModeMenu.IsVisible = true;
        settingsModeNav.IsVisible = settingsTabs.IsVisible = false;
        settingsSimpleMode.Focus();
    }

    private void OpenSimpleSettings(object? sender, RoutedEventArgs args) => OpenSettingsTab(1);

    private void OpenAdvancedSettings(object? sender, RoutedEventArgs args) => OpenSettingsTab(0);

    private void OpenSettingsLink(object? sender, RoutedEventArgs args)
    {
        if (sender is Button button && int.TryParse(button.Tag?.ToString(), out var index))
            OpenSettingsTab(index);
    }

    private void OpenSettingsTab(int index)
    {
        navSettings.IsChecked = true;
        settingsModeNav.IsVisible = settingsTabs.IsVisible = true;
        settingsModeMenu.IsVisible = false;
        var simple = index is 1 or 5 or 6;
        simpleSettingsLinks.IsVisible = simpleAutoCheckSettings.IsVisible = simple;
        advancedSettingsLinks.IsVisible = !simple;
        for (var i = 0; i < settingsTabs.Children.Count; i++)
            settingsTabs.Children[i].IsVisible = i == index;
        if (simple && _connectionModules is { } modules) _ = modules.RefreshForBasicSettingsAsync();
    }

    private async void ApplyEmbeddedSettings(object? sender, EventArgs args)
    {
        try { if (ViewModel != null) await ViewModel.Reload(); }
        catch (Exception error) { Logging.SaveLog("ApplyEmbeddedSettings", error); NoticeManager.Instance.Enqueue(FoxUi.T("تنظیمات ذخیره نشد. دوباره تلاش کنید.", "Could not save your settings. Try again."), NoticeSeverity.Error); }
    }
}

namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel : MyReactiveObject
{
    public Interaction<string, RxVoid> SetClipboardDataInteraction { get; } = new();
    public Interaction<RxVoid, string?> PasswordInputInteraction { get; } = new();
    public Interaction<RxVoid, RxVoid> DispatcherRefreshIconInteraction { get; } = new();
    public EventChannel<bool> SubscriptionsUpdateRequested { get; } = new();
    public EventChannel<bool?> ShowHideWindowRequested { get; } = new();

    private static readonly Lazy<StatusBarViewModel> _instance = new(() => new());
    public static StatusBarViewModel Instance => _instance.Value;

    public EventChannel<string> SetDefaultServerRequested { get; } = new();
    public EventChannel<RxVoid> ReloadRequested { get; } = new();
    public EventChannel<RxVoid> AddServerViaScanRequested { get; } = new();
    public EventChannel<RxVoid> AddServerViaClipboardRequested { get; } = new();
    public EventChannel<RxVoid> ToggleConnectionRequested { get; } = new();
    public EventChannel<RxVoid> QuickConnectionRequested { get; } = new();
    public EventChannel<RxVoid> SmartConnectionRequested { get; } = new();
    public EventChannel<(string IndexId, AvailabilityCheckResult Result)> AvailabilityResultUpdated { get; } = new();

    #region ObservableCollection

    public BulkObservableCollection<RoutingItem> RoutingItems { get; } = [];

    public BulkObservableCollection<ComboItem> Servers { get; } = [];

    [Reactive]
    public partial RoutingItem SelectedRouting { get; set; }

    [Reactive]
    public partial ComboItem SelectedServer { get; set; }

    [Reactive]
    public partial bool BlServers { get; set; }

    #endregion ObservableCollection

    public ReactiveCommand<RxVoid, RxVoid> AddServerViaClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateViaProxyCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CopyProxyCmdToClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> NotifyLeftClickCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ShowWindowCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> HideWindowCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ToggleConnectionCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> QuickConnectionCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SmartConnectionCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RefreshAvailabilityCmd { get; }

    #region System Proxy

    [Reactive]
    public partial bool BlSystemProxyClear { get; set; }

    [Reactive]
    public partial bool BlSystemProxySet { get; set; }

    [Reactive]
    public partial bool BlSystemProxyNothing { get; set; }

    [Reactive]
    public partial bool BlSystemProxyPac { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> SystemProxyClearCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxySetCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxyNothingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxyPacCmd { get; }

    [Reactive]
    public partial bool BlRouting { get; set; }

    [Reactive]
    public partial int SystemProxySelected { get; set; }

    [Reactive]
    public partial bool BlSystemProxyPacVisible { get; set; }

    #endregion System Proxy

    #region UI

    [Reactive]
    public partial string InboundDisplay { get; set; }

    [Reactive]
    public partial string InboundLanDisplay { get; set; }

    [Reactive]
    public partial string RunningServerDisplay { get; set; }

    [Reactive]
    public partial string RunningServerToolTipText { get; set; }

    [Reactive]
    public partial string RunningInfoDisplay { get; set; }

    [Reactive]
    public partial string SpeedProxyDisplay { get; set; }

    [Reactive]
    public partial string SpeedDirectDisplay { get; set; }
    [Reactive] public partial string TotalTrafficDisplay { get; set; }
    [Reactive] public partial string DownloadTotal { get; set; } = "0 KB";
    [Reactive] public partial string UploadTotal { get; set; } = "0 KB";
    [Reactive] public partial string SessionDownload { get; set; } = "—";
    [Reactive] public partial string SessionUpload { get; set; } = "—";
    [Reactive] public partial string SessionTrafficStatus { get; set; } = "";
    [Reactive] public partial bool HasSessionTraffic { get; set; }
    public string ThisConnectionLabel => TrafficText("این اتصال", "This connection");
    public string TrafficRateLabel => TrafficText("سرعت فعلی", "Live rate");
    public string StoredProfileUsageLabel => TrafficText("مصرف ثبت‌شدهٔ پروفایل", "Recorded profile usage");
    private long? _displayedTrafficSession;
    [Reactive] public partial string DownloadRate { get; set; } = "0 KB/s";
    [Reactive] public partial string UploadRate { get; set; } = "0 KB/s";
    [Reactive] public partial string PingDisplay { get; set; }
    [Reactive] public partial string LocationDisplay { get; set; }
    [Reactive] public partial string LocationCountry { get; set; }
    [Reactive] public partial bool IsConnected { get; set; }
    [Reactive] public partial bool IsRefreshingAvailability { get; set; }
    [Reactive] public partial bool CanRefreshAvailability { get; set; }
    [Reactive] public partial string ConnectionStatusText { get; set; }
    private int _availabilityProbeRunning;
    public string RefreshAvailabilityToolTip => TrafficText("به‌روزرسانی پینگ و لوکیشن", "Refresh ping and location");

    [Reactive]
    public partial bool EnableTun { get; set; }

    [Reactive]
    public partial bool BlIsNonWindows { get; set; }

    #endregion UI

    public StatusBarViewModel()
    {
        _config = AppManager.Instance.Config;
        SelectedRouting = new();
        SelectedServer = new();
        RunningServerToolTipText = GetRunningServerToolTipText("-");
        ConnectionStatusText = ResUI.DicodeTunConnect;
        TotalTrafficDisplay = $"{ResUI.DicodeTrafficTotal} ↑ 0 KB  ↓ 0 KB";
        PingDisplay = $"{ResUI.DicodePingLabel}: —";
        LocationDisplay = ResUI.DicodeNoLocation;
        BlSystemProxyPacVisible = Utils.IsWindows();
        BlIsNonWindows = Utils.IsNonWindows();

        if (_config.TunModeItem.EnableTun && !_config.TunModeItem.UseSystemProxyMode)
        {
            EnableTun = true;
        }
        else
        {
            _config.TunModeItem.EnableTun = EnableTun = false;
        }

        #region WhenAnyValue && ReactiveCommand

        this.WhenAnyValue(
                x => x.SelectedRouting,
                y => y != null && !y.Remarks.IsNullOrEmpty())
            .Subscribe(async c => await RoutingSelectedChangedAsync(c));

        this.WhenAnyValue(
                x => x.SelectedServer,
                y => y != null && !y.Text.IsNullOrEmpty())
            .Subscribe(ServerSelectedChanged);

        SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
        this.WhenAnyValue(
                x => x.SystemProxySelected,
                y => y >= 0)
            .Subscribe(async c => await DoSystemProxySelected(c));

        this.WhenAnyValue(
                x => x.EnableTun,
                y => y == true)
            .Subscribe(async c => await DoEnableTun(c));

        CopyProxyCmdToClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await CopyProxyCmdToClipboard();
        });

        NotifyLeftClickCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(null);
            await Task.CompletedTask;
        });
        ShowWindowCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(true);
            await Task.CompletedTask;
        });
        HideWindowCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(false);
            await Task.CompletedTask;
        });
        ToggleConnectionCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ToggleConnectionRequested.Publish();
            await Task.CompletedTask;
        });
        QuickConnectionCmd = ReactiveCommand.Create(() => { QuickConnectionRequested.Publish(); });
        SmartConnectionCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            SmartConnectionRequested.Publish();
            await Task.CompletedTask;
        });
        RefreshAvailabilityCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await TestServerAvailability(ConnectionHealthTrigger.Manual);
        });

        AddServerViaClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
            {
                await AddServerViaClipboard();
            });
        AddServerViaScanCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaScan();
        });
        SubUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(false);
        });
        SubUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(true);
        });

        //System proxy
        SystemProxyClearCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.ForcedClear);
        });
        SystemProxySetCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.ForcedChange);
        });
        SystemProxyNothingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.Unchanged);
        });
        SystemProxyPacCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.Pac);
        });

        #endregion WhenAnyValue && ReactiveCommand

        #region AppEvents

        this.WhenAnyValue(x => x.IsConnected).DistinctUntilChanged().Subscribe(connected =>
        {
            if (!connected || _displayedTrafficSession is null)
                ClearSessionTraffic(connected);
            if (!connected)
            {
                PingDisplay = $"{ResUI.DicodePingLabel}: —";
                LocationCountry = string.Empty;
                LocationDisplay = ResUI.DicodeNoLocation;
            }
            CanRefreshAvailability = connected && !IsRefreshingAvailability;
        });
        this.WhenAnyValue(x => x.IsRefreshingAvailability).DistinctUntilChanged().Subscribe(refreshing =>
        {
            CanRefreshAvailability = IsConnected && !refreshing;
        });

        AppEvents.DispatcherStatisticsRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async result => await UpdateStatistics(result));

        AppEvents.SysProxyChangeRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async result => await SetListenerType(result));

        #endregion AppEvents

        _ = Init();
    }

    private async Task Init()
    {
        await ConfigHandler.InitBuiltinRouting(_config);
        await RefreshRoutingsMenu();
        await InboundDisplayStatus();
        await ChangeSystemProxyAsync(_config.SystemProxyItem.SysProxyType, true);

        BlRouting = true;
    }

    private async Task CopyProxyCmdToClipboard()
    {
        var cmd = Utils.IsWindows() ? "set" : "export";
        var address = $"{Global.Loopback}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}";

        var sb = new StringBuilder();
        sb.AppendLine($"{cmd} http_proxy={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} https_proxy={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} all_proxy={Global.Socks5Protocol}{address}");
        sb.AppendLine("");
        sb.AppendLine($"{cmd} HTTP_PROXY={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} HTTPS_PROXY={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} ALL_PROXY={Global.Socks5Protocol}{address}");

        await SetClipboardDataInteraction.HandleSafe(sb.ToString());
    }

    private async Task AddServerViaClipboard()
    {
        AddServerViaClipboardRequested.Publish();
        await Task.Delay(1000);
    }

    private async Task AddServerViaScan()
    {
        AddServerViaScanRequested.Publish();
        await Task.Delay(1000);
    }

    private async Task UpdateSubscriptionProcess(bool blProxy)
    {
        SubscriptionsUpdateRequested.Publish(blProxy);
        await Task.Delay(1000);
    }

    public async Task RefreshServersBiz()
    {
        await RefreshServersMenu();

        //display running server
        var running = await ConfigHandler.GetDefaultServer(_config);
        if (running != null)
        {
            RunningServerDisplay = running.GetSummary();
            RunningServerToolTipText = GetRunningServerToolTipText(RunningServerDisplay);
        }
        else
        {
            RunningServerDisplay = ResUI.CheckServerSettings;
            RunningServerToolTipText = GetRunningServerToolTipText(RunningServerDisplay);
        }
    }

    private string GetRunningServerToolTipText(string serverInfo)
    {
        return Utils.IsLinux() ? Global.AppName : serverInfo;
    }

    private async Task RefreshServersMenu()
    {
        var lstModel = await AppManager.Instance.ProfileModels(_config.SubIndexId, "");

        if (lstModel?.Count > _config.GuiItem.TrayMenuServersLimit)
        {
            BlServers = false;
            return;
        }

        var models = lstModel.Select(it => new ComboItem { ID = it.IndexId, Text = it.GetSummary() }).ToList();

        BlServers = true;
        Servers.Clear();
        Servers.AddRange(models);

        // Update the ItemsSource before SelectedItem so a collection reset does not clear the tray selection.
        SelectedServer = models.FirstOrDefault(it => it.ID == _config.IndexId) ?? new();
    }

    private void ServerSelectedChanged(bool c)
    {
        if (!c)
        {
            return;
        }
        if (SelectedServer == null)
        {
            return;
        }
        if (SelectedServer.ID.IsNullOrEmpty())
        {
            return;
        }
        SetDefaultServerRequested.Publish(SelectedServer.ID);
    }

    public Task<AvailabilityCheckResult?> TestServerAvailability() => TestServerAvailability(ConnectionHealthTrigger.Manual);

    internal async Task<AvailabilityCheckResult?> TestServerAvailability(ConnectionHealthTrigger trigger)
    {
        var item = await ConfigHandler.GetDefaultServer(_config);
        if (item == null)
        {
            return null;
        }
        if (Interlocked.CompareExchange(ref _availabilityProbeRunning, 1, 0) != 0)
        {
            return null;
        }

        RxSchedulers.MainThreadScheduler.Schedule(() => IsRefreshingAvailability = true);
        await TestServerAvailabilitySub(ResUI.Speedtesting);
        try
        {
            var session = CoreManager.Instance.SessionId;
            var result = await Task.Run(() => ConnectionHandler.RunAvailabilityCheckDetailed(trigger));
            if (!CoreManager.Instance.IsRunning || session != CoreManager.Instance.SessionId ||
                result.Delay == ConnectionHandler.AutomaticSkippedDelay)
            {
                await TestServerAvailabilitySub(string.Empty);
                return null;
            }
            var country = result.Location?.Country;
            PingDisplay = result.Delay > 0 ? $"{ResUI.DicodePingLabel}: {result.Delay} ms" : ResUI.DicodePingFailed;
            LocationCountry = country.IsNotEmpty() ? country : string.Empty;
            LocationDisplay = country.IsNotEmpty() ? country! : ResUI.DicodeNoLocation;
            var msg = $"{PingDisplay} · {LocationDisplay}";
            NoticeManager.Instance.SendMessageEx(msg);
            await TestServerAvailabilitySub(string.Empty);
            var availability = new AvailabilityCheckResult(result.Delay, result.Location?.ToString());
            if (trigger == ConnectionHealthTrigger.Manual && item.IndexId.IsNotEmpty())
            {
                AvailabilityResultUpdated.Publish((item.IndexId, availability));
            }
            return availability;
        }
        finally
        {
            Interlocked.Exchange(ref _availabilityProbeRunning, 0);
            RxSchedulers.MainThreadScheduler.Schedule(() => IsRefreshingAvailability = false);
        }
    }

    private async Task TestServerAvailabilitySub(string msg)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            _ = TestServerAvailabilityResult(msg);
        });
        await Task.CompletedTask;
    }

    public async Task TestServerAvailabilityResult(string msg)
    {
        RunningInfoDisplay = msg;
        await Task.CompletedTask;
    }

    private static string CountryFlag(string country)
    {
        var code = country.Trim().ToUpperInvariant();
        if (code.Length != 2 || code.Any(ch => ch is < 'A' or > 'Z')) return "🏳️";
        return string.Concat(code.Select(ch => char.ConvertFromUtf32(0x1F1E6 + ch - 'A')));
    }

    #region System proxy and Routings

    private async Task SetListenerType(ESysProxyType type)
    {
        if (_config.SystemProxyItem.SysProxyType == type)
        {
            return;
        }
        _config.SystemProxyItem.SysProxyType = type;
        await ChangeSystemProxyAsync(type, true);
        NoticeManager.Instance.SendMessageEx($"{ResUI.TipChangeSystemProxy} - {_config.SystemProxyItem.SysProxyType}");

        SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
        await ConfigHandler.SaveConfig(_config);
    }

    public async Task ChangeSystemProxyAsync(ESysProxyType type, bool blChange)
    {
        await SysProxyHandler.UpdateSysProxy(_config, false);

        BlSystemProxyClear = type == ESysProxyType.ForcedClear;
        BlSystemProxySet = type == ESysProxyType.ForcedChange;
        BlSystemProxyNothing = type == ESysProxyType.Unchanged;
        BlSystemProxyPac = type == ESysProxyType.Pac;

        if (blChange)
        {
            await DispatcherRefreshIconInteraction.HandleSafe(RxVoid.Default);
        }
    }

    public async Task RefreshRoutingsMenu()
    {
        var routings = await AppManager.Instance.RoutingItems();

        RoutingItems.Clear();
        RoutingItems.AddRange(routings);

        SelectedRouting = routings.FirstOrDefault(t => t.IsActive == true);
    }

    private async Task RoutingSelectedChangedAsync(bool c)
    {
        if (!c)
        {
            return;
        }

        if (SelectedRouting == null)
        {
            return;
        }

        var item = await AppManager.Instance.GetRoutingItem(SelectedRouting?.Id);
        if (item is null)
        {
            return;
        }

        if (await ConfigHandler.SetDefaultRouting(_config, item) == 0)
        {
            NoticeManager.Instance.SendMessageEx(ResUI.TipChangeRouting);
            ReloadRequested.Publish();
            await DispatcherRefreshIconInteraction.HandleSafe(RxVoid.Default);
        }
    }

    private async Task DoSystemProxySelected(bool c)
    {
        if (!c)
        {
            return;
        }
        if (_config.SystemProxyItem.SysProxyType == (ESysProxyType)SystemProxySelected)
        {
            return;
        }
        await SetListenerType((ESysProxyType)SystemProxySelected);
    }

    private async Task DoEnableTun(bool c)
    {
        if (_config.TunModeItem.EnableTun == EnableTun)
        {
            return;
        }

        _config.TunModeItem.EnableTun = EnableTun;

        if (EnableTun && !await AllowEnableTunAsync())
        {
            // When running as a non-administrator, reboot to administrator mode
            if (Utils.IsWindows())
            {
                _config.TunModeItem.EnableTun = false;
                await AppManager.Instance.RebootAsAdmin();
                return;
            }
            else
            {
                var password = await PasswordInputInteraction.HandleSafe(RxVoid.Default);
                if (password.IsNullOrEmpty())
                {
                    _config.TunModeItem.EnableTun = false;
                    return;
                }
            }
        }

        await ConfigHandler.SaveConfig(_config);
        ReloadRequested.Publish();
    }

    public async Task<bool> EnsureTunPermissionAsync()
    {
        if (!_config.TunModeItem.EnableTun || Utils.IsWindows() || Utils.IsAdministrator()
            || AppManager.Instance.LinuxSudoPwd.IsNotEmpty() || await LinuxTunPermission.HasConfiguredCapabilitiesAsync(_config)) return true;
        var password = await PasswordInputInteraction.HandleSafe(RxVoid.Default);
        if (password.IsNullOrEmpty()) return false;
        AppManager.Instance.LinuxSudoPwd = password;
        return true;
    }

    private async Task<bool> AllowEnableTunAsync()
    {
        if (Utils.IsWindows())
        {
            return Utils.IsAdministrator();
        }
        else if (Utils.IsLinux())
        {
            return AppManager.Instance.LinuxSudoPwd.IsNotEmpty() || await LinuxTunPermission.HasConfiguredCapabilitiesAsync(_config);
        }
        else if (Utils.IsMacOS())
        {
            return AppManager.Instance.LinuxSudoPwd.IsNotEmpty();
        }
        return false;
    }

    #endregion System proxy and Routings

    #region UI

    public async Task InboundDisplayStatus()
    {
        StringBuilder sb = new();
        sb.Append($"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}");
        if (_config.Inbound.First().SecondLocalPortEnabled)
        {
            sb.Append($",{AppManager.Instance.GetLocalPort(EInboundProtocol.socks2)}");
        }
        sb.Append(']');
        InboundDisplay = $"{ResUI.LabLocal}:{sb}";

        if (_config.Inbound.First().AllowLANConn)
        {
            var lan = _config.Inbound.First().NewPort4LAN
                ? $"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks3)}]"
                : $"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}]";
            InboundLanDisplay = $"{ResUI.LabLAN}:{lan}";
        }
        else
        {
            InboundLanDisplay = $"{ResUI.LabLAN}:{Global.None}";
        }
        await Task.CompletedTask;
    }

    private static string TrafficText(string persian, string english) =>
        (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa" ? persian : english;

    private void ClearSessionTraffic(bool connected)
    {
        _displayedTrafficSession = null;
        HasSessionTraffic = false;
        SessionUpload = SessionDownload = "—";
        UploadRate = DownloadRate = "—";
        SessionTrafficStatus = !connected
            ? TrafficText("برای دیدن مصرف این اتصال، وصل شوید.", "Connect to see this session’s usage.")
            : !_config.GuiItem.EnableStatistics && !_config.GuiItem.DisplayRealTimeSpeed
                ? TrafficText("آمار ترافیک در تنظیمات خاموش است.", "Traffic statistics are disabled in Settings.")
                : TrafficText("در انتظار آمار هسته…", "Waiting for traffic counters…");
    }

    public async Task UpdateStatistics(ServerSpeedItem update)
    {
        if (!_config.GuiItem.EnableStatistics && !_config.GuiItem.DisplayRealTimeSpeed)
            return;

        var runtime = CoreManager.Instance;
        if (!IsConnected || !runtime.IsRunning || update.RuntimeSessionId != runtime.SessionId)
            return;

        try
        {
            _displayedTrafficSession = update.RuntimeSessionId;
            var aggregate = AppManager.Instance.IsRunningCore(ECoreType.sing_box);
            SessionTrafficStatus = aggregate
                ? TrafficText("آمار کلی هسته، نه مصرف هر پراکسی", "Core-wide counters, not per-proxy usage")
                : TrafficText("ترافیک پراکسی، بدون ترافیک مستقیم", "Proxy traffic, excluding direct traffic");
            SessionDownload = Utils.HumanFy(update.SessionDown);
            SessionUpload = Utils.HumanFy(update.SessionUp);
            DownloadTotal = Utils.HumanFy(update.TotalDown);
            UploadTotal = Utils.HumanFy(update.TotalUp);
            TotalTrafficDisplay = $"{ResUI.DicodeTrafficTotal} ↑ {UploadTotal}  ↓ {DownloadTotal}";
            HasSessionTraffic = true;

            if (!_config.GuiItem.DisplayRealTimeSpeed) return;
            DownloadRate = Utils.HumanFy(update.ProxyDown) + "/s";
            UploadRate = Utils.HumanFy(update.ProxyUp) + "/s";
            if (aggregate)
            {
                SpeedProxyDisplay = string.Format(ResUI.SpeedDisplayText, EInboundProtocol.mixed, Utils.HumanFy(update.ProxyUp), Utils.HumanFy(update.ProxyDown));
                SpeedDirectDisplay = string.Empty;
            }
            else
            {
                SpeedProxyDisplay = string.Format(ResUI.SpeedDisplayText, Global.ProxyTag, Utils.HumanFy(update.ProxyUp), Utils.HumanFy(update.ProxyDown));
                SpeedDirectDisplay = string.Format(ResUI.SpeedDisplayText, Global.DirectTag, Utils.HumanFy(update.DirectUp), Utils.HumanFy(update.DirectDown));
            }
        }
        catch
        {
        }
        await Task.CompletedTask;
    }

    #endregion UI
}

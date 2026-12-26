namespace ServiceLib.ViewModels;

public partial class MainWindowViewModel : MyReactiveObject
{
    public Interaction<RxVoid, string?> ReadTextFromClipboardInteraction { get; } = new();
    public Interaction<RxVoid, byte[]?> ScanScreenInteraction { get; } = new();
    public Interaction<RxVoid, string?> BrowseImageFileInteraction { get; } = new();
    public Interaction<bool?, RxVoid> ShowHideWindowInteraction { get; } = new();

    public bool DesignMode { get; set; }

    public ProfilesViewModel ProfilesViewModel { get; } = new();
    public MsgViewModel MsgViewModel { get; } = new();
    public ClashProxiesViewModel ClashProxiesViewModel { get; } = new();
    public ClashConnectionsViewModel ClashConnectionsViewModel { get; } = new();
    public CheckUpdateViewModel CheckUpdateViewModel { get; } = new();
    public BackupAndRestoreViewModel BackupAndRestoreViewModel { get; } = new();
    public StatusBarViewModel StatusBarViewModel { get; } = StatusBarViewModel.Instance;

    #region Menu

    //servers
    public ReactiveCommand<RxVoid, RxVoid> AddVmessServerCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> AddVlessServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddShadowsocksServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddSocksServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddHttpServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddTrojanServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddHysteria2ServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddTuicServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddWireguardServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddAnytlsServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddNaiveServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddMasqueServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddCustomServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddCustomOutboundServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddPolicyGroupServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddProxyChainServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaImageCmd { get; }

    //Subscription
    public ReactiveCommand<RxVoid, RxVoid> SubSettingCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> SubUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateViaProxyCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubGroupUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubGroupUpdateViaProxyCmd { get; }

    //Setting
    public ReactiveCommand<RxVoid, RxVoid> OptionSettingCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RoutingSettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> DomainFilterSettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> DNSSettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SanctionsServicesCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> FullConfigTemplateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> GlobalHotkeySettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RebootAsAdminCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearServerStatisticsCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenTheFileLocationCmd { get; }

    //Presets
    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetDefaultCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetRussiaCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetIranCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetChinaCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> ReloadCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelRefreshCmd { get; }
    private CancellationTokenSource? _refreshCts;

    [Reactive]
    public partial bool BlReloadEnabled { get; set; }

    [Reactive]
    public partial bool ShowClashUI { get; set; }

    [Reactive]
    public partial int TabMainSelectedIndex { get; set; }

    [Reactive] public partial bool IsPreparing { get; set; }
    [Reactive] public partial bool IsPreparationRefreshing { get; set; }
    [Reactive] public partial string PreparationStatus { get; set; } = "";
    [Reactive] public partial bool BlIsWindows { get; set; }

    [Reactive] public partial bool BlNewUpdate { get; set; }

    [Reactive] public partial EGirdOrientation MainGirdOrientation { get; set; }

    #endregion Menu

    #region Init

    public MainWindowViewModel()
    {
        _config = AppManager.Instance.Config;
        BlIsWindows = Utils.IsWindows();
        MainGirdOrientation = _config.UiItem.MainGirdOrientation;

        #region WhenAnyValue && ReactiveCommand

        //servers
        AddVmessServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.VMess);
        });
        AddVlessServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.VLESS);
        });
        AddShadowsocksServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Shadowsocks);
        });
        AddSocksServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.SOCKS);
        });
        AddHttpServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.HTTP);
        });
        AddTrojanServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Trojan);
        });
        AddHysteria2ServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Hysteria2);
        });
        AddTuicServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.TUIC);
        });
        AddWireguardServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.WireGuard);
        });
        AddAnytlsServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Anytls);
        });
        AddNaiveServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Naive);
        });
        AddMasqueServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.MASQUE);
        });
        AddCustomServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Custom);
        });
        AddCustomOutboundServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Outbound);
        });
        AddPolicyGroupServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.PolicyGroup);
        });
        AddProxyChainServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.ProxyChain);
        });
        AddServerViaClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaClipboardAsync(null);
        });
        AddServerViaScanCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaScanAsync();
        });
        AddServerViaImageCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaImageAsync();
        });

        //Subscription
        SubSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SubSettingAsync();
        });

        SubUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess("", false);
        });
        SubUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess("", true);
        });
        SubGroupUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(_config.SubIndexId, false);
        });
        SubGroupUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(_config.SubIndexId, true);
        });

        //Setting
        OptionSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await OptionSettingAsync();
        });
        RoutingSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await RoutingSettingAsync();
        });
        DomainFilterSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            if (await AppManager.Instance.WindowDialog.ShowDialogAsync(new DomainFilterSettingViewModel()) == true)
            {
                await Reload();
            }
        });
        SanctionsServicesCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AppManager.Instance.WindowDialog.ShowDialogAsync(new SanctionsServicesViewModel());
        });
        DNSSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await DNSSettingAsync();
        });
        FullConfigTemplateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await FullConfigTemplateAsync();
        });
        GlobalHotkeySettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            var globalHotkeySettingViewModel = new GlobalHotkeySettingViewModel();
            if (await AppManager.Instance.WindowDialog.ShowDialogAsync(globalHotkeySettingViewModel) == true)
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
            }
        });
        RebootAsAdminCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AppManager.Instance.RebootAsAdmin();
        });
        ClearServerStatisticsCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ClearServerStatistics();
        });
        OpenTheFileLocationCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await OpenTheFileLocation();
        });

        CancelRefreshCmd = ReactiveCommand.Create(() => _refreshCts?.Cancel());
        ReloadCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await RefreshSubscriptionsNow();
        });

        RegionalPresetDefaultCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Default);
        });

        RegionalPresetRussiaCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Russia);
        });

        RegionalPresetIranCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Iran);
        });

        RegionalPresetChinaCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.China);
        });

        #endregion WhenAnyValue && ReactiveCommand

        #region AppEvents

        AppEvents.AddServerViaClipboardRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaClipboardAsync(null));

        AppEvents.HasUpdateNotified
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(bl => BlNewUpdate = bl);

        #endregion AppEvents

        ProfilesViewModel.RefreshServersRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await RefreshServersDispatcherAsync());

        ProfilesViewModel.StartConnection = StartConnectionAsync;
        ProfilesViewModel.StopConnection = StopConnectionAsync;
        ProfilesViewModel.IsConnectionRequested = () => _connectionDesired;
        ProfilesViewModel.ConnectionStartRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async _ => await StartConnectionAsync());
        ProfilesViewModel.ConnectionStopRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async _ => await StopConnectionAsync());

        var vmReloadRequestedList = new List<IObservable<RxVoid>>
        {
            ProfilesViewModel.ReloadRequested.AsObservable(),
            StatusBarViewModel.ReloadRequested.AsObservable(),
            CheckUpdateViewModel.ReloadRequested.AsObservable(),
        };

        foreach (var reloadRequested in vmReloadRequestedList)
        {
            reloadRequested
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .SubscribeAsync(async _ => await Reload());
        }

        StatusBarViewModel.AddServerViaScanRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaScanAsync());

        StatusBarViewModel.AddServerViaClipboardRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaClipboardAsync(null));

        StatusBarViewModel.ShowHideWindowRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async blShow =>
            {
                await ShowHideWindowInteraction.HandleSafe(blShow);
            });

        StatusBarViewModel.SetDefaultServerRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async indexId => await ProfilesViewModel.SetDefaultServer(indexId));

        StatusBarViewModel.SubscriptionsUpdateRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async blProxy => await UpdateSubscriptionProcess("", blProxy));

        StatusBarViewModel.ToggleConnectionRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async _ => await ProfilesViewModel.ConnectSelectedAsync());
        StatusBarViewModel.QuickConnectionRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async _ => await ProfilesViewModel.ConnectBestAsync(quick: true));
        StatusBarViewModel.SmartConnectionRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async _ => await ProfilesViewModel.ConnectBestAsync());
        StatusBarViewModel.AvailabilityResultUpdated.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(async update =>
            {
                await ProfilesViewModel.SetSpeedTestResult(new()
                {
                    IndexId = update.IndexId,
                    Delay = update.Result.Time > 0 ? update.Result.Time.ToString() : null,
                    IpInfo = update.Result.Ip.IsNotEmpty() ? update.Result.Ip : null
                });
            });
        ProfilesViewModel.WhenAnyValue(x => x.IsConnected, x => x.ConnectionStatusText, (connected, status) => (connected, status))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(state =>
            {
                StatusBarViewModel.IsConnected = state.Item1;
                StatusBarViewModel.ConnectionStatusText = state.Item2;
            });

        _ = Init();
    }

    private async Task Init()
    {
        AppManager.Instance.ShowInTaskbar = true;

        if (DesignMode)
        {
            return;
        }

        //await ConfigHandler.InitBuiltinRouting(_config);
        await ConfigHandler.InitBuiltinDNS(_config);
        await ConfigHandler.InitBuiltinFullConfigTemplate(_config);
        await ProfileExManager.Instance.Init();
        await CoreManager.Instance.Init(_config, UpdateHandler);
        CoreManager.Instance.RecoveryExit += RecoverUnexpectedCoreExitAsync;
        EntryHopService.Failed += async () => {
            var selected = await AppManager.Instance.GetProfileItem(_config.IndexId);
            if (selected is not null && _config.EntryHopItem.Applies(selected)) {
                await CoreManager.Instance.CoreStop();
                await RecoverUnexpectedCoreExitAsync(DesktopRecoveryExit.FromEntryHop());
            }
        };
        await CertPemManager.Instance.Init(_config);
        TaskManager.Instance.RegUpdateTask(_config, UpdateTaskHandler);

        if (_config.GuiItem.EnableStatistics || _config.GuiItem.DisplayRealTimeSpeed)
        {
            await StatisticsManager.Instance.Init(_config, UpdateStatisticsHandler);
        }
        await RefreshServersDispatcherAsync();

        await Reload();

        // Startup subscription refresh and the first real-path test are
        // orchestrated by the window after the cached list has been painted.
    }

    #endregion Init

    #region Actions

    private async Task UpdateHandler(bool notify, string msg)
    {
        NoticeManager.Instance.SendMessage(msg);
        if (notify)
        {
            NoticeManager.Instance.Enqueue(msg);
        }
        await Task.CompletedTask;
    }

    private async Task UpdateTaskHandler(bool success, string msg)
    {
        NoticeManager.Instance.SendMessageEx(msg);
        if (IsRefreshing && msg.IsNotEmpty())
            RxSchedulers.MainThreadScheduler.Schedule(() => RefreshStatus = msg);
        if (success)
        {
            var indexIdOld = _config.IndexId;
            await RefreshServersDispatcherAsync();

            // Background subscription/updater work must not tear down a healthy TUN.
            // Refreshed profiles are used on the next explicit connection.
            if (CoreManager.Instance.IsRunning)
            {
                Logging.SaveLog("Background update completed while TUN is active; core reload deferred.");
            }
            else if (indexIdOld != _config.IndexId || _config.SubIndexId.IsNullOrEmpty())
            {
                await Reload();
            }
            else
            {
                // The activity config belongs to the current group.
                var profile = await AppManager.Instance.GetProfileItem(_config.IndexId);
                if (profile != null && profile.Subid == _config.SubIndexId)
                {
                    await Reload();
                }
            }

            if (_config.UiItem.EnableAutoAdjustMainLvColWidth)
            {
                await ProfilesViewModel.AdjustMainLvColWidth();
            }
        }
    }

    private async Task UpdateStatisticsHandler(ServerSpeedItem update)
    {
        if (!AppManager.Instance.ShowInTaskbar)
        {
            return;
        }
        AppEvents.DispatcherStatisticsRequested.Publish(update);
        await Task.CompletedTask;
    }

    #endregion Actions

    #region Servers && Groups

    private readonly SemaphoreSlim _refreshServersSemaphore = new(1, 1);

    private async Task RefreshServers()
    {
        await ProfilesViewModel.RefreshServersBiz();
        await StatusBarViewModel.RefreshServersBiz();

        // await Task.Delay(200);
    }

    private async Task RefreshServersDispatcherAsync()
    {
        //await Observable.Start(async () => await RefreshServers(), RxSchedulers.MainThreadScheduler);
        await _refreshServersSemaphore.WaitAsync();
        try
        {
            await Signal.FromAsync(async () =>
            {
                await RefreshServers();
                return RxVoid.Default;
            })
                .SubscribeOn(RxSchedulers.MainThreadScheduler)
                .ToTask();
        }
        finally
        {
            _refreshServersSemaphore.Release();
        }
    }

    private async Task RefreshSubscriptions()
    {
        //await Observable.Start(async () => await ProfilesViewModel.RefreshSubscriptions(), RxSchedulers.MainThreadScheduler);
        await Signal.FromAsync(async () =>
            {
                await ProfilesViewModel.RefreshSubscriptions();
                return RxVoid.Default;
            })
            .SubscribeOn(RxSchedulers.MainThreadScheduler)
            .ToTask();
    }

    #endregion Servers && Groups

    #region Add Servers

    public async Task AddServerAsync(EConfigType eConfigType)
    {
        ProfileItem item = new()
        {
            Subid = _config.SubIndexId,
            ConfigType = eConfigType,
            IsSub = false,
        };

        bool? ret = false;
        if (eConfigType is EConfigType.Custom or EConfigType.Outbound)
        {
            var addServer2ViewModel = new AddServer2ViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addServer2ViewModel);
        }
        else if (eConfigType.IsGroupType())
        {
            var addGroupServerViewModel = new AddGroupServerViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addGroupServerViewModel);
        }
        else
        {
            var addServerViewModel = new AddServerViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addServerViewModel);
        }
        if (ret == true)
        {
            await RefreshServersDispatcherAsync();
            if (item.IndexId == _config.IndexId)
            {
                await Reload();
            }
        }
    }

    public async Task AddServerViaClipboardAsync(string? clipboardData)
    {
        var stringData = clipboardData;
        if (clipboardData == null)
        {
            var result = await ReadTextFromClipboardInteraction.HandleSafe(RxVoid.Default);
            if (result.IsNullOrEmpty())
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
                return;
            }
            stringData = result;
        }
        var ret = await ConfigHandler.AddBatchServers(_config, stringData, _config.SubIndexId, false);
        if (ret > 0)
        {
            await RefreshSubscriptions();
            await RefreshServersDispatcherAsync();
            NoticeManager.Instance.Enqueue(string.Format(ResUI.SuccessfullyImportedServerViaClipboard, ret));
        }
        else
        {
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
        }
    }

    public async Task AddServerViaScanAsync()
    {
        var result = await ScanScreenInteraction.HandleSafe(RxVoid.Default);
        await ScanScreenResult(result);
    }

    public async Task ScanScreenResult(byte[]? bytes)
    {
        var result = QRCodeUtils.ParseBarcode(bytes);
        await AddScanResultAsync(result);
    }

    public async Task AddServerViaImageAsync()
    {
        var imageFileName = await BrowseImageFileInteraction.HandleSafe(RxVoid.Default);
        await AddScanResultAsync(imageFileName);
    }

    public async Task ScanImageResult(string fileName)
    {
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        var result = QRCodeUtils.ParseBarcode(fileName);
        await AddScanResultAsync(result);
    }

    private async Task AddScanResultAsync(string? result)
    {
        if (result.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue(ResUI.NoValidQRcodeFound);
        }
        else
        {
            var ret = await ConfigHandler.AddBatchServers(_config, result, _config.SubIndexId, false);
            if (ret > 0)
            {
                await RefreshSubscriptions();
                await RefreshServersDispatcherAsync();
                NoticeManager.Instance.Enqueue(ResUI.SuccessfullyImportedServerViaScan);
            }
            else
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            }
        }
    }

    #endregion Add Servers

    #region Subscription

    private async Task SubSettingAsync()
    {
        var subSettingViewModel = new SubSettingViewModel();
        if (await AppManager.Instance.WindowDialog.ShowDialogAsync(subSettingViewModel) == true)
        {
            await RefreshSubscriptions();
        }
    }

    [Reactive] public partial bool IsRefreshing { get; set; }
    [Reactive] public partial string RefreshStatus { get; set; }

    private async Task RefreshSubscriptionsNow()
    {
        if (IsRefreshing) return;
        using var cancellation = new CancellationTokenSource();
        _refreshCts = cancellation;
        IsRefreshing = true;
        ProfilesViewModel.IsRefreshing = true;
        RefreshStatus = ResUI.DicodeRefreshRunning;
        try
        {
            await ProfilesViewModel.StopDiagnosticsAsync(cancellation.Token);
            var anySuccess = false;
            await Task.Run(async () => await SubscriptionHandler.UpdateProcess(_config, _config.SubIndexId ?? "", false, async (success, message) => {
                anySuccess |= success; await UpdateTaskHandler(success, message);
            }, cancellation.Token));
            await ProfilesViewModel.RefreshSubscriptions();
            await RefreshServersDispatcherAsync();
            if (anySuccess)
            {
                var primary = (await AppManager.Instance.SubItems())?.FirstOrDefault(x => x.Url == DicodePingBootstrap.DefaultSubscriptionUrl);
                if (primary is not null && DicodePingBootstrap.ShouldPrepare(_config, primary) && (string.IsNullOrEmpty(_config.SubIndexId) || _config.SubIndexId == primary!.Id))
                {
                    ProfilesViewModel.IsRefreshing = false;
                    await ProfilesViewModel.ServerSpeedtest(ESpeedActionType.FastRealping, await AppManager.Instance.ProfileItems(primary!.Id) ?? [], cancellation.Token);
                    await ConfigHandler.SortServers(_config, primary.Id, nameof(EServerColName.DelayVal), true);
                    await RefreshServersDispatcherAsync();
                }
            }
            RefreshStatus = anySuccess ? ResUI.DicodeRefreshFinished : ResUI.DicodeRefreshFailed;
            NoticeManager.Instance.SendMessageAndEnqueue(RefreshStatus);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            RefreshStatus = ResUI.SpeedtestingStop;
            NoticeManager.Instance.SendMessageAndEnqueue(RefreshStatus);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Subscription refresh", ex);
            RefreshStatus = ResUI.DicodeRefreshFailed;
        }
        finally { _refreshCts = null; ProfilesViewModel.IsRefreshing = false; IsRefreshing = false; }
    }

    public async Task UpdateSubscriptionProcess(string subId, bool blProxy)
    {
        if (IsRefreshing || ProfilesViewModel.ProbeRuns.Any(x => x.IsRunning))
        {
            NoticeManager.Instance.Enqueue(ResUI.DicodeProbeRunning);
            return;
        }
        await Task.Run(async () => await SubscriptionHandler.UpdateProcess(_config, subId, blProxy, UpdateTaskHandler));
    }

    #endregion Subscription

    #region Setting

    private async Task OptionSettingAsync()
    {
        var settingViewModel = new OptionSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(settingViewModel);
        if (ret == true)
        {
            MainGirdOrientation = _config.UiItem.MainGirdOrientation;
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                await StatusBarViewModel.InboundDisplayStatus();
            });
            await Reload();
        }
    }

    private async Task RoutingSettingAsync()
    {
        var routingSettingViewModel = new RoutingSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(routingSettingViewModel);
        if (ret == true)
        {
            await ConfigHandler.InitBuiltinRouting(_config);
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                await StatusBarViewModel.RefreshRoutingsMenu();
            });
            await Reload();
        }
    }

    private async Task DNSSettingAsync()
    {
        var dnsSettingViewModel = new DNSSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(dnsSettingViewModel);
        if (ret == true)
        {
            await Reload();
        }
    }

    private async Task FullConfigTemplateAsync()
    {
        var fullConfigTemplateViewModel = new FullConfigTemplateViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(fullConfigTemplateViewModel);
        if (ret == true)
        {
            await Reload();
        }
    }

    private async Task ClearServerStatistics()
    {
        await StatisticsManager.Instance.ClearAllServerStatistics();
        await RefreshServersDispatcherAsync();
    }

    private async Task OpenTheFileLocation()
    {
        var path = Utils.StartupPath();
        if (Utils.IsWindows())
        {
            ProcUtils.ProcessStart(path);
        }
        else if (Utils.IsLinux())
        {
            ProcUtils.ProcessStart("xdg-open", path);
        }
        else if (Utils.IsMacOS())
        {
            ProcUtils.ProcessStart("open", path);
        }
        await Task.CompletedTask;
    }

    #endregion Setting

    #region core job

    private bool _hasNextReloadJob = false;
    private bool _connectionDesired;
    public bool IsConnectionRequested => _connectionDesired;
    public string? LastConnectionError { get; private set; }
    private long _connectionIntentVersion;
    private readonly SemaphoreSlim _reloadSemaphore = new(1, 1);
    private int _unexpectedExitRecovery;
    private long _lastRecoveryIntent = -1;
    private CancellationTokenSource? _connectionProbeCts;

    private async Task StartConnectionAsync()
    {
        _connectionDesired = true;
        var intentVersion = Interlocked.Increment(ref _connectionIntentVersion);
        await ProfilesViewModel.StopDiagnosticsAsync();
        if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion)) return;
        _config.TunModeItem.EnableTun = !_config.TunModeItem.UseSystemProxyMode;
        await ConfigHandler.SaveConfig(_config);
        if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion)) return;
        await Reload(forceStart: true);
    }

    public async Task ConnectPoolProfileAsync(string indexId, CancellationToken token, long? requestVersion = null)
    {
        var version = requestVersion ?? ProfilesViewModel.ConnectionRequestVersion;
        void CheckRequest()
        {
            token.ThrowIfCancellationRequested();
            if (!ProfilesViewModel.IsConnectionRequestCurrent(version)) throw new OperationCanceledException("Connection cancelled by user");
        }
        CheckRequest();
        token.ThrowIfCancellationRequested();
        // Do not publish two competing start/reload events from the pool window.
        await _reloadSemaphore.WaitAsync(token);
        _reloadSemaphore.Release();
        CheckRequest();
        await ConfigHandler.SetDefaultServerIndex(_config, indexId);
        CheckRequest();
        await StartConnectionAsync();
        await _reloadSemaphore.WaitAsync(token);
        _reloadSemaphore.Release();
        CheckRequest();
        if (!CoreManager.Instance.IsRunning) throw new IOException(LastConnectionError ?? "The complete Fox/TUN connection did not start; see the report.");
        await PoolNetwork.WaitForListenerAsync(() => AppManager.Instance.GetLocalPort(EInboundProtocol.socks), token);
        await ProfilesViewModel.RefreshServers();
    }

    private readonly record struct RecoveryRetry(DesktopRecoveryExit Exit, long Intent);

    private async Task RecoverUnexpectedCoreExitAsync(DesktopRecoveryExit exit)
    {
        var disposition = DesktopRecoveryIntake.Classify(exit);
        var intentVersion = Volatile.Read(ref _connectionIntentVersion);
        if (disposition == DesktopRecoveryIntakeDisposition.Ignore || !_connectionDesired ||
            Volatile.Read(ref _lastRecoveryIntent) == intentVersion ||
            Interlocked.Exchange(ref _unexpectedExitRecovery, 1) == 1)
        {
            return;
        }
        try
        {
            if (intentVersion != Volatile.Read(ref _connectionIntentVersion)) return;
            Interlocked.Exchange(ref _lastRecoveryIntent, intentVersion);
            Logging.SaveLog($"TUN watchdog: unexpected core exit {exit.ExitCode}; recovering the requested connection.");
            await Task.Delay(1200);
            if (_connectionDesired && intentVersion == Volatile.Read(ref _connectionIntentVersion) && !CoreManager.Instance.IsRunning)
            {
                if (disposition is DesktopRecoveryIntakeDisposition.Stage or DesktopRecoveryIntakeDisposition.SelectionBound)
                    await ReloadCoreAsync(forceStart: true, new RecoveryRetry(exit, intentVersion));
                else
                    await Reload(forceStart: true);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _unexpectedExitRecovery, 0);
        }
    }

    private async Task StopConnectionAsync()
    {
        _connectionDesired = false;
        Interlocked.Increment(ref _connectionIntentVersion);
        ProfilesViewModel.CancelPendingConnections();
        try { _connectionProbeCts?.Cancel(); } catch (ObjectDisposedException) { }
        _hasNextReloadJob = false;
        // Serialize an explicit stop behind any in-flight core replacement. If the
        // user clicks Disconnect during startup, the final state is still stopped.
        await _reloadSemaphore.WaitAsync();
        try
        {
            await CoreManager.Instance.CoreStop();
            await SysProxyHandler.UpdateSysProxy(_config, true);
        }
        finally
        {
            _reloadSemaphore.Release();
        }
        ShowClashUI = false;
        ProfilesViewModel.IsConnected = false;
        ProfilesViewModel.ConnectionStatusText = ResUI.DicodeTunConnect;
        NoticeManager.Instance.Enqueue(ResUI.DicodeTunDisconnected);
    }

    public Task Reload(bool forceStart = false) => ReloadCoreAsync(forceStart, null);

    private async Task ReloadCoreAsync(bool forceStart, RecoveryRetry? retry)
    {
        // Settings, selection, subscription refreshes and background jobs may ask for a
        // reload.  They are allowed to replace an already-running core, but must never
        // undo an explicit user disconnect.
        if (!_connectionDesired && !CoreManager.Instance.IsRunning)
        {
            return;
        }

        var intentVersion = retry?.Intent ?? Interlocked.Read(ref _connectionIntentVersion);
        var scopedReceipt = retry?.Exit.Primary.ReadyPrimary;
        var core = CoreManager.Instance;
        bool RetryIntentAndSelectionCurrent() => scopedReceipt is not null &&
            _connectionDesired && intentVersion == Interlocked.Read(ref _connectionIntentVersion) &&
            scopedReceipt.SelectedProfile?.IsCurrent(AppManager.Instance.Config) == true;
        bool RetryStillCurrent() => scopedReceipt is not null && RetryIntentAndSelectionCurrent() &&
            core.IsCurrentRecoveryReceipt(scopedReceipt) && !core.IsRunning;
        var fence = retry.HasValue
            ? new DesktopRecoveryStartFence(RetryStillCurrent, RetryIntentAndSelectionCurrent) : null;

        if (retry is { } known)
        {
            // A typed veto never enters legacy lookup, startup, cleanup, or OS
            // work. Continuing the old path is not a staged launch permit.
            if (DesignMode || !await DesktopRecoveryIntake.TryEnterExistingReloadAsync(
                    _reloadSemaphore, known.Exit, RetryStillCurrent,
                    () => AppManager.Instance.Config, receipt => core.StageDesktopRecoveryAsync(receipt)))
                return;
        }
        // Explicit callers must wait for an in-flight replacement to finish.
        else if (forceStart)
        {
            await _reloadSemaphore.WaitAsync();
        }
        else if (!await _reloadSemaphore.WaitAsync(0))
        {
            _hasNextReloadJob = true;
            return;
        }

        if (DesignMode)
        {
            _reloadSemaphore.Release();
            return;
        }

        try
        {
            if (retry.HasValue && !RetryStillCurrent()) return;
            SetReloadEnabled(false);

            RxSchedulers.MainThreadScheduler.Schedule(() =>
            {
                if (TabMainSelectedIndex < 0)
                {
                    TabMainSelectedIndex = 0;
                }
            });
            // The default lookup can change the selection on missing rows.
            // An existing receipt-bound retry never gets that fallback.
            var profileItem = scopedReceipt is not null
                ? await DesktopRecoveryIntake.ReadExactSelectedProfileAsync(scopedReceipt, RetryStillCurrent,
                    () => AppManager.Instance.Config, AppManager.Instance.GetProfileItem)
                : await ConfigHandler.GetDefaultServer(_config);
            if (_config.EntryHopItem.Enabled &&
                (_config.EntryHopItem.NormalizedChainRole == "standalone" ||
                 profileItem is null ||
                 string.Equals(_config.IndexId, EntryHopConfiguration.StandaloneNodeId, StringComparison.Ordinal)))
            {
                profileItem = EntryHopItem.CreateStandaloneProfile(_config.EntryHopItem);
            }
            if (retry.HasValue && (!RetryStillCurrent() || (profileItem is null && !_config.EntryHopItem.Enabled))) return;
            if (profileItem == null)
            {
                NoticeManager.Instance.Enqueue(ResUI.CheckServerSettings);
                return;
            }
            if (!await StatusBarViewModel.EnsureTunPermissionAsync()) return;
            if (retry.HasValue && !RetryStillCurrent()) return;
            var allResult = await CoreConfigContextBuilder.BuildAll(_config, profileItem);
            NoticeManager.Instance.NotifyValidatorResult(allResult.CombinedValidatorResult);
            if (!allResult.Success)
            {
                return;
            }

            if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion))
            {
                return;
            }

            var enteredLegacyLoad = false;
            string? loadFailure = null;
            await Task.Run(async () =>
            {
                if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion) ||
                    retry.HasValue && !RetryStillCurrent())
                {
                    return;
                }
                var guardNamedProxy = fence is not null && OperatingSystem.IsWindows() &&
                    _config.SystemProxyItem.SysProxyType == ESysProxyType.ForcedChange;
                bool NamedProxyStillSelected() => _config.SystemProxyItem.SysProxyType == ESysProxyType.ForcedChange;
                Func<Func<bool>, Task<bool>>? applyRecoveryProxy = !guardNamedProxy ? null
                    : stillOwned => SysProxyHandler.UpdateSysProxy(_config, false,
                        () => NamedProxyStillSelected() && stillOwned());
                if (!await core.LoadCoreFencedAsync(
                        allResult.MainResult.Context, allResult.PreSocksResult?.Context, fence, applyRecoveryProxy))
                {
                    if (fence is null) loadFailure = core.LastStartupError;
                    return;
                }
                if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion) ||
                    fence?.IsCurrent() == false) return;
                enteredLegacyLoad = true;
                if (!core.IsRunning) throw new IOException(core.LastStartupError ?? ResUI.DicodeTunFailedNotice);
                if (!guardNamedProxy) await SysProxyHandler.UpdateSysProxy(_config, false);
                using var probe = new CancellationTokenSource();
                _connectionProbeCts = probe;
                if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion)) probe.Cancel();
                try {
                    if (!await CoreManager.Instance.VerifyTrafficAsync(probe.Token)) {
                        ProfileExManager.Instance.SetTestDelay(profileItem.IndexId, -1);
                        // An unreachable test URL is a diagnostic, not a failed core/TUN start.
                        Logging.SaveLog(ResUI.DicodeTrafficVerificationFailed);
                        NoticeManager.Instance.SendMessageAndEnqueue(ResUI.DicodeTrafficVerificationFailed);
                    }
                } finally { _connectionProbeCts = null; }
                if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion)) return;
                await Task.Delay(1000);
            });
            // Never attribute old-profile traffic or successful UI state to a
            // rejected/stale profile attempt. A valid existing route remains intact.
            if (!enteredLegacyLoad)
            {
                if (loadFailure is not null && intentVersion == Interlocked.Read(ref _connectionIntentVersion))
                    LastConnectionError = loadFailure;
                return;
            }
            if (!CoreManager.Instance.IsRunning)
            {
                _connectionDesired = false;
            }
            else if (_config.GuiItem.GpsSpoofingEnabled &&
                     string.Equals(_config.GuiItem.GpsSpoofingMode, "exit-ip", StringComparison.OrdinalIgnoreCase))
            {
                _ = Task.Run(() => DesktopGpsSpoofingService.SyncWithExitIpAsync(_config));
            }
            if (_config.GuiItem.AutoCheckConnectedRoute)
            {
                RxSchedulers.MainThreadScheduler.Schedule(async () =>
                {
                    if (!_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion)) return;
                    var session = CoreManager.Instance.SessionId;
                    var result = await StatusBarViewModel.TestServerAvailability(ConnectionHealthTrigger.AutoCheck);
                    if (result == null || profileItem.IndexId.IsNullOrEmpty() || session != CoreManager.Instance.SessionId
                        || !_connectionDesired || intentVersion != Interlocked.Read(ref _connectionIntentVersion))
                    {
                        return;
                    }

                    await ProfilesViewModel.SetSpeedTestResult(new()
                    {
                        IndexId = profileItem.IndexId,
                        Delay = result.Time > 0 ? result.Time.ToString() : null,
                        IpInfo = result.Ip.IsNotEmpty() ? result.Ip : null
                    });
                });
            }

            var showClashUI = AppManager.Instance.IsRunningCore(ECoreType.sing_box);
            if (showClashUI)
            {
                //await Observable.Start(async () =>
                //{
                //    await ClashProxiesViewModel.ProxiesReload();
                //}, RxSchedulers.MainThreadScheduler);
                await Signal.FromAsync(async () =>
                    {
                        await ClashProxiesViewModel.ProxiesReload();
                        return RxVoid.Default;
                    }).SubscribeOn(RxSchedulers.MainThreadScheduler)
                    .ToTask();
            }

            LastConnectionError = null;
            ReloadResult(showClashUI);
        }
        catch (Exception error)
        {
            if (intentVersion != Interlocked.Read(ref _connectionIntentVersion) ||
                fence?.IsCurrent() == false) return;
            LastConnectionError = error.Message; _connectionDesired = false; _hasNextReloadJob = false;
            await CoreManager.Instance.CoreStop();
            await SysProxyHandler.UpdateSysProxy(_config, true);
            Logging.SaveLog("Connection startup", error);
            NoticeManager.Instance.SendMessageAndEnqueue(error.Message);
            RxSchedulers.MainThreadScheduler.Schedule(() => {
                ShowClashUI = false;
                ProfilesViewModel.IsConnected = false; ProfilesViewModel.ConnectionStatusText = ResUI.DicodeTunConnect;
            });
        }
        finally
        {
            SetReloadEnabled(true);
            _reloadSemaphore.Release();
            //If there is a next reload job, execute it.
            if (_hasNextReloadJob && _connectionDesired)
            {
                _hasNextReloadJob = false;
                await Reload();
            }
        }
    }

    private void ReloadResult(bool showClashUI)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            ShowClashUI = showClashUI;
            if (!showClashUI || TabMainSelectedIndex < 0)
            {
                TabMainSelectedIndex = 0;
            }
        });
    }

    private void SetReloadEnabled(bool enabled)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() => BlReloadEnabled = enabled);
    }

    #endregion core job

    #region Presets

    public async Task ApplyRegionalPreset(EPresetType type)
    {
        await ConfigHandler.ApplyRegionalPreset(_config, type);
        await ConfigHandler.InitRouting(_config);
        RxSchedulers.MainThreadScheduler.Schedule(async () =>
        {
            await StatusBarViewModel.RefreshRoutingsMenu();
        });

        await ConfigHandler.SaveConfig(_config);
        await new UpdateService(_config, UpdateTaskHandler).UpdateGeoFileAll();
        await Reload();
    }

    #endregion Presets
}

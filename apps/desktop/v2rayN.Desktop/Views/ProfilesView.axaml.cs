using Avalonia.VisualTree;
using System.Collections.Specialized;
using System.Text.Json;
using DialogHostAvalonia;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView : ReactiveUserControl<ProfilesViewModel>
{
    private static Config _config;
    private static readonly string _tag = "ProfilesView";

    // Appearance preference only: never mutate SubItem.Enabled or any stored
    // profile, nor stop a connection when its subscription is hidden.
    private const string HiddenSubscriptionsFile = "desktop-hidden-subscriptions.json";
    private readonly HashSet<string> _hiddenSubscriptionIds = new(StringComparer.Ordinal);
    private bool _showHiddenSubscriptions;
    private bool _syncingSubscriptionPicker;
    private bool _subscriptionDialogOpen;
    private SubItem[] _visibleSubscriptions = [];

    private sealed class VisibilitySubscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }

    private static string VisibilityText(string fa, string en) =>
        (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa" ? fa : en;

    private void ReadHiddenSubscriptionIds()
    {
        try
        {
            var file = Utils.GetConfigPath(HiddenSubscriptionsFile);
            if (File.Exists(file) && new FileInfo(file).Length <= 1024 * 1024)
                _hiddenSubscriptionIds.UnionWith(JsonSerializer.Deserialize<string[]>(File.ReadAllText(file)) ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable preference must not prevent opening Profiles.
        }
    }

    private static void SaveHiddenSubscriptionIds(HashSet<string> ids)
    {
        var file = Utils.GetConfigPath(HiddenSubscriptionsFile);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(ids.Order().ToArray()));
            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private void ToggleSelectedSubscriptionVisibility()
    {
        if (ViewModel?.SelectedSub?.Id is not { Length: > 0 } id)
            return;
        var updated = new HashSet<string>(_hiddenSubscriptionIds, StringComparer.Ordinal);
        if (!updated.Remove(id))
            updated.Add(id);
        try { SaveHiddenSubscriptionIds(updated); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NoticeManager.Instance.Enqueue(VisibilityText("ذخیرهٔ وضعیت نمایش اشتراک ممکن نشد.", "Could not save subscription visibility."));
            return;
        }
        _hiddenSubscriptionIds.Clear();
        _hiddenSubscriptionIds.UnionWith(updated);
        RefreshSubscriptionPicker();
        RefreshVisibleProfiles();
    }

    private void ToggleShowHiddenSubscriptions()
    {
        _showHiddenSubscriptions = !_showHiddenSubscriptions;
        RefreshSubscriptionPicker();
        RefreshVisibleProfiles();
    }

    private void UpdateSubscriptionVisibilityLabels()
    {
        var selectedId = ViewModel?.SelectedSub?.Id;
        menuToggleSubVisibility.IsEnabled = !string.IsNullOrEmpty(selectedId);
        menuToggleSubVisibility.Header = selectedId is not null && _hiddenSubscriptionIds.Contains(selectedId)
            ? VisibilityText("بازگرداندن این اشتراک", "Restore this subscription")
            : VisibilityText("پنهان‌کردن این اشتراک", "Hide this subscription");
        var hiddenCount = ViewModel?.SubItems.Count(item => item.Id is not null && _hiddenSubscriptionIds.Contains(item.Id)) ?? 0;
        var toggleText = _showHiddenSubscriptions
            ? VisibilityText("پنهان‌کردن اشتراک‌های مخفی", "Hide hidden subscriptions")
            : VisibilityText($"نمایش اشتراک‌های مخفی ({hiddenCount})", $"Show hidden subscriptions ({hiddenCount})");
        menuShowHiddenSubs.IsVisible = btnShowHiddenSubs.IsVisible = hiddenCount > 0;
        menuShowHiddenSubs.Header = btnShowHiddenSubs.Content = toggleText;
    }

    private void RefreshSubscriptionPicker()
    {
        if (ViewModel is not { } model || _syncingSubscriptionPicker)
            return;
        _syncingSubscriptionPicker = true;
        try
        {
            var groups = _showHiddenSubscriptions || _hiddenSubscriptionIds.Count == 0
                ? model.SubItems.ToArray()
                : model.SubItems.Where(item => item.Id is null || !_hiddenSubscriptionIds.Contains(item.Id)).ToArray();
            _visibleSubscriptions = groups;
            var selected = groups.FirstOrDefault(item => item.Id == model.SelectedSub?.Id) ?? groups.FirstOrDefault();
            if (selected is not null && model.SelectedSub != selected)
                model.SelectedSub = selected;
            selectedSubscriptionText.Text = selected?.Remarks ?? ResUI.DicodeSources;
            btnChooseSubscription.IsEnabled = groups.Length != 0;
            UpdateSubscriptionVisibilityLabels();
        }
        finally { _syncingSubscriptionPicker = false; }
    }

    private async Task ChooseSubscriptionAsync()
    {
        if (_subscriptionDialogOpen || TopLevel.GetTopLevel(this) is not Window owner || ViewModel is not { } model)
            return;
        _subscriptionDialogOpen = true;
        try
        {
            var chosen = await new SubscriptionPickerWindow(owner, _visibleSubscriptions, model.SelectedSub)
                .ShowDialog<SubItem?>(owner);
            // Resolve against current entries in case a sync replaced the rows while the dialog was open.
            if (chosen is not null && _visibleSubscriptions.FirstOrDefault(item => item.Id == chosen.Id) is { } current)
                model.SelectedSub = current;
        }
        finally { _subscriptionDialogOpen = false; }
    }

    private void RefreshVisibleProfiles()
    {
        if (ViewModel is not { } model)
            return;
        if (_showHiddenSubscriptions || _hiddenSubscriptionIds.Count == 0)
        {
            if (!ReferenceEquals(lstProfiles.ItemsSource, model.ProfileItems))
                lstProfiles.ItemsSource = model.ProfileItems;
            return;
        }
        var previous = lstProfiles.SelectedItem as ProfileItemModel;
        var visible = model.ProfileItems
            .Where(item => item.Subid is null || !_hiddenSubscriptionIds.Contains(item.Subid)).ToArray();
        lstProfiles.ItemsSource = visible;
        if (previous is not null)
            lstProfiles.SelectedItem = visible.FirstOrDefault(item => item.IndexId == previous.IndexId);
    }

    private void ProfileRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid row) return;
        var narrow = e.NewSize.Width < 640;
        if (row.Tag is bool previous && previous == narrow) return;
        row.Tag = narrow;
        row.ColumnDefinitions = new ColumnDefinitions(narrow ? "36,*,76" : "36,2*,3*,76");
        foreach (var control in row.Children)
        {
            if (control.Classes.Contains("ProfileActions")) Grid.SetColumn(control, narrow ? 2 : 3);
            if (control.Classes.Contains("MetricRow"))
            {
                Grid.SetRow(control, narrow ? 1 : 0);
                Grid.SetColumn(control, narrow ? 0 : 2);
                Grid.SetColumnSpan(control, narrow ? 3 : 1);
            }
        }
    }

    public ProfilesView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => {
            profileToolsScroller.MaxHeight = Math.Clamp(e.NewSize.Height * 0.25, 64, 190);
            btnChooseSubscription.Width = Math.Clamp(e.NewSize.Width - 44, 140, 236);
            txtServerFilter.Width = Math.Clamp(e.NewSize.Width - 44, 120, 200);
            listHint.IsVisible = e.NewSize.Width >= 480 && e.NewSize.Height >= 480;
        };
        lstProfiles.SizeChanged += (_, _) => lstProfiles.Classes.Set("narrow", lstProfiles.Bounds.Width < 660);

        _config = AppManager.Instance.Config;
        if (!Design.IsDesignMode)
            ReadHiddenSubscriptionIds();
        menuToggleSubVisibility.Click += (_, _) => ToggleSelectedSubscriptionVisibility();
        menuShowHiddenSubs.Click += (_, _) => ToggleShowHiddenSubscriptions();
        btnShowHiddenSubs.Click += (_, _) => ToggleShowHiddenSubscriptions();
        btnChooseSubscription.Click += async (_, _) => await ChooseSubscriptionAsync();

        menuSelectAll.Click += menuSelectAll_Click;
        btnAutofitColumnWidth.Click += BtnAutofitColumnWidth_Click;
        txtServerFilter.KeyDown += TxtServerFilter_KeyDown;
        lstProfiles.KeyDown += LstProfiles_KeyDown;
        lstProfiles.SelectionChanged += lstProfiles_SelectionChanged;
        lstProfiles.DoubleTapped += LstProfiles_DoubleTapped;

        this.WhenActivated(disposables =>
        {
            if (ViewModel is null) return;
            var model = ViewModel;
            NotifyCollectionChangedEventHandler updateGroups = (_, _) => RefreshSubscriptionPicker();
            NotifyCollectionChangedEventHandler updateProfiles = (_, _) => RefreshVisibleProfiles();
            model.SubItems.CollectionChanged += updateGroups;
            model.ProfileItems.CollectionChanged += updateProfiles;
            new VisibilitySubscription(() =>
            {
                model.SubItems.CollectionChanged -= updateGroups;
                model.ProfileItems.CollectionChanged -= updateProfiles;
            }).DisposeWith(disposables);
            RefreshSubscriptionPicker();
            RefreshVisibleProfiles();
            this.Bind(ViewModel, vm => vm.SelectedProfile, v => v.lstProfiles.SelectedItem).DisposeWith(disposables);
            this.WhenAnyValue(v => v.ViewModel!.SelectedSub).Subscribe(_ => RefreshSubscriptionPicker()).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ServerFilter, v => v.txtServerFilter.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddSubCmd, v => v.btnAddSub).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.EditSubCmd, v => v.btnEditSub).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.EditSubCmd, v => v.menuSubEdit).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddSubCmd, v => v.menuSubAdd).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.DeleteSubCmd, v => v.menuSubDelete).DisposeWith(disposables);

            //servers delete
            this.BindCommand(ViewModel, vm => vm.EditServerCmd, v => v.menuEditServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveServerCmd, v => v.menuRemoveServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveDuplicateServerCmd, v => v.menuRemoveDuplicateServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CopyServerCmd, v => v.menuCopyServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SetDefaultServerCmd, v => v.menuSetDefaultServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ShareServerCmd, v => v.menuShareServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GenGroupAllServerCmd, v => v.menuGenGroupAllServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GenGroupRegionServerCmd, v => v.menuGenGroupRegionServer).DisposeWith(disposables);

            //servers move
            //this.OneWayBind(ViewModel, vm => vm.SubItems, v => v.cmbMoveToGroup.ItemsSource).DisposeWith(disposables);
            //this.Bind(ViewModel, vm => vm.SelectedMoveToGroup, v => v.cmbMoveToGroup.SelectedItem).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.MoveTopCmd, v => v.menuMoveTop).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveUpCmd, v => v.menuMoveUp).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveDownCmd, v => v.menuMoveDown).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveBottomCmd, v => v.menuMoveBottom).DisposeWith(disposables);

            //servers ping
            this.BindCommand(ViewModel, vm => vm.MixedTestServerCmd, v => v.menuMixedTestServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.TcpingServerCmd, v => v.menuTcpingServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RealPingServerCmd, v => v.menuRealPingServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.LocationTestCmd, v => v.btnLocationTest).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SecurityTestCmd, v => v.btnSecurityTest).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SanctionsTestCmd, v => v.btnSanctionsTest).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.UdpTestServerCmd, v => v.menuUdpTestServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SpeedServerCmd, v => v.menuSpeedServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SortServerResultCmd, v => v.menuSortServerResult).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveInvalidServerResultCmd, v => v.menuRemoveInvalidServerResult).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.FastRealPingCmd, v => v.btnFastRealPing).DisposeWith(disposables);

            //servers export
            this.BindCommand(ViewModel, vm => vm.Export2ClientConfigCmd, v => v.menuExport2ClientConfig).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ClientConfigClipboardCmd, v => v.menuExport2ClientConfigClipboard).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ShareUrlCmd, v => v.menuExport2ShareUrl).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ShareUrlBase64Cmd, v => v.menuExport2ShareUrlBase64).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2InnerUriCmd, v => v.menuExport2InnerUri).DisposeWith(disposables);

            ViewModel.ShowYesNoInteraction.RegisterHandler(async interaction =>
            {
                var message = interaction.Input;
                var result = await UI.ShowYesNo(message);
                interaction.SetOutput(result == ButtonResult.Yes);
            }).DisposeWith(disposables);

            ViewModel.SaveFileDialogInteraction.RegisterHandler(async interaction =>
            {
                var viewModel = ViewModel;
                if (viewModel is null)
                {
                    interaction.SetOutput(false);
                    return;
                }
                var profileItem = interaction.Input;
                var fileName = await UI.SaveFileDialog("");
                if (fileName.IsNullOrEmpty())
                {
                    interaction.SetOutput(false);
                    return;
                }
                await viewModel.Export2ClientConfigResult(fileName, profileItem);
                interaction.SetOutput(true);
            }).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                var strData = interaction.Input;
                await AvaUtils.SetClipboardData(this, strData);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesFocusInteraction.RegisterHandler(interaction =>
            {
                lstProfiles.Focus();
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ShareServerInteraction.RegisterHandler(async interaction =>
            {
                var url = interaction.Input;
                if (url.IsNullOrEmpty())
                {
                    interaction.SetOutput(RxVoid.Default);
                    return;
                }
                await ShareServer(url);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.DispatcherRefreshServersBizInteraction.RegisterHandler(interaction =>
            {
                Dispatcher.UIThread.Post(RefreshServersBiz, DispatcherPriority.Default);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.AdjustMainLvColWidthInteraction.RegisterHandler(interaction =>
            {
                //AutofitColumnWidth();
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);
        });


    }

    #region Event

    public async Task ShareServer(string url)
    {
        if (url.IsNullOrEmpty())
        {
            return;
        }

        var dialog = new QrcodeView(url);
        await DialogHost.Show(dialog);
    }

    public void RefreshServersBiz()
    {
        if (lstProfiles.SelectedIndex >= 0)
        {
            lstProfiles.ScrollIntoView(lstProfiles.SelectedItem);
        }
    }

    private void lstProfiles_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel != null)
        {
            ViewModel.SelectedProfiles = lstProfiles.SelectedItems.Cast<ProfileItemModel>().ToList();
        }
    }

    private void LstProfiles_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        var source = e.Source as Border;
        if (source?.Name == "HeaderBackground")
        {
            return;
        }

        if (_config.UiItem.DoubleClick2Activate)
        {
            ViewModel?.SetDefaultServer();
        }
        else
        {
            ViewModel?.EditServerAsync();
        }
    }

    private void menuSelectAll_Click(object? sender, RoutedEventArgs e)
    {
        lstProfiles.SelectAll();
    }

    private async void LstProfiles_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.A:
                    menuSelectAll_Click(null, null);
                    break;

                case Key.C:
                    ViewModel?.Export2ShareUrlAsync(false);
                    break;

                case Key.D:
                    ViewModel?.EditServerAsync();
                    break;

                case Key.F:
                    ViewModel?.ShareServerAsync();
                    break;

                case Key.O:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Tcping);
                    break;

                case Key.R:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Realping);
                    break;

                case Key.T:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Speedtest);
                    break;

                case Key.E:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Mixedtest);
                    break;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                    if (lstProfiles.SelectedItems is { Count: 1 } &&
                        lstProfiles.SelectedItem is ProfileItemModel profile && ViewModel is { } model)
                    {
                        e.Handled = true;
                        try { await model.SetDefaultServer(profile.IndexId); }
                        catch (Exception error) { Logging.SaveLog(_tag, error); }
                    }
                    break;

                case Key.Delete:
                case Key.Back:
                    ViewModel?.RemoveServerAsync();
                    break;

                case Key.T:
                    ViewModel?.MoveServer(EMove.Top);
                    break;

                case Key.U:
                    ViewModel?.MoveServer(EMove.Up);
                    break;

                case Key.D:
                    ViewModel?.MoveServer(EMove.Down);
                    break;

                case Key.B:
                    ViewModel?.MoveServer(EMove.Bottom);
                    break;

                case Key.Escape:
                    ViewModel?.ServerSpeedtestStop();
                    break;
            }
        }
    }

    private void BtnAutofitColumnWidth_Click(object? sender, RoutedEventArgs e)
    {
        AutofitColumnWidth();
    }

    private void AutofitColumnWidth() { }
    private async void ConnectProfile(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || sender is not Button { DataContext: ProfileItemModel item }) return;
        try { await ViewModel.ConnectProfileAsync(item.IndexId); } catch (Exception ex) { Logging.SaveLog(_tag, ex); }
        e.Handled = true;
    }
    private async void EditProfile(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || sender is not Button { DataContext: ProfileItemModel item }) return;
        lstProfiles.SelectedItem = item;
        try { await ViewModel.EditServerAsync(); } catch (Exception ex) { Logging.SaveLog(_tag, ex); }
        e.Handled = true;
    }
    private async void SortByLatency(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null) await ViewModel.SortServer(nameof(EServerColName.DelayVal), fixedAscending: true);
    }

    private async void SortBySpeed(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null) await ViewModel.SortServer(nameof(EServerColName.SpeedVal), fixedAscending: false);
    }
    private void StopDiagnostics(object? sender, RoutedEventArgs e) => ViewModel?.ServerSpeedtestStop();

    private void TxtServerFilter_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Return)
        {
            ViewModel?.RefreshServers();
        }
    }

    #endregion Event

    private void StorageUI() { }
}

using DialogHostAvalonia;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class StatusBarView : ReactiveUserControl<StatusBarViewModel>
{
    private static Config _config;
    private string? _homeColumns;

    private void ConnectionLayoutSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Grid) ApplyConnectionLayout(e.NewSize.Width);
    }

    private void ApplyConnectionLayout(double width)
    {
        var grid = connectionLayout;
        var glass = Classes.Contains("DicodeGlassHome");
        var narrow = width < (glass ? Math.Max(450, FontSize * 32) : Math.Max(640, FontSize * 44));
        btnToggleConnection.Width = btnToggleConnection.Height = glass ? (narrow ? 86 : 112) : (narrow ? 96 : 132);
        homeActions.Spacing = glass ? 8 : 18;
        grid.RowSpacing = glass ? 12 : 18;
        grid.ColumnSpacing = glass ? 22 : 20;
        var columns = narrow ? "*" : glass ? "152,*" : "180,*";
        if (_homeColumns != columns)
        {
            _homeColumns = columns;
            grid.ColumnDefinitions = new ColumnDefinitions(columns);
        }
        foreach (var child in grid.Children)
        {
            if (child.Classes.Contains("ConnectionDetails")) { Grid.SetColumn(child, narrow ? 0 : 1); Grid.SetRow(child, narrow ? 1 : 0); }
            if (child.Classes.Contains("ConnectionHint")) Grid.SetColumnSpan(child, narrow ? 1 : 2);
        }
    }

    private void HomeMetricsSizeChanged(object? sender, SizeChangedEventArgs e) => ApplyMetricWidths(e.NewSize.Width);

    private void ApplyMetricWidths(double width)
    {
        var glass = Classes.Contains("DicodeGlassHome");
        const int gap = 10;
        var stacked = width < Math.Max(292, FontSize * 19);
        for (var index = 0; index < homeMetrics.Children.Count; index++)
        {
            var child = homeMetrics.Children[index];
            if (!glass || width < 24)
            {
                child.ClearValue(WidthProperty);
                child.ClearValue(MarginProperty);
                continue;
            }

            child.Width = Math.Floor(stacked ? width : (width - gap) / 2);
            child.Margin = new Thickness(0, 0, !stacked && index == 0 ? gap : 0, stacked && index == 0 ? 8 : 0);
        }
        homeStoredUsageBox.Margin = glass ? new Thickness(0, 8, 0, 0) : new Thickness(0, 8, 0, 0);
    }

    public StatusBarView()
    {
        InitializeComponent();

        _config = AppManager.Instance.Config;
        IDisposable? appearance = null;
        Loaded += (_, _) =>
        {
            appearance ??= this.GetResourceObservable("DicodeGlassEnabled").Subscribe(value =>
            {
                Classes.Set("DicodeGlassHome", value is true);
                ApplyConnectionLayout(connectionLayout.Bounds.Width);
                ApplyMetricWidths(homeMetrics.Bounds.Width);
            });
        };
        Unloaded += (_, _) =>
        {
            appearance?.Dispose();
            appearance = null;
        };

        txtRunningServerDisplay.Tapped += TxtRunningServerDisplay_Tapped;
        txtRunningInfoDisplay.Tapped += TxtRunningServerDisplay_Tapped;

        this.WhenActivated(disposables =>
        {
            if (ViewModel is null) return;
            //status bar
            this.OneWayBind(ViewModel, vm => vm.InboundDisplay, v => v.txtInboundDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.InboundLanDisplay, v => v.txtInboundLanDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.RunningServerDisplay, v => v.txtRunningServerDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.RunningInfoDisplay, v => v.txtRunningInfoDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SpeedProxyDisplay, v => v.txtSpeedProxyDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SpeedDirectDisplay, v => v.txtSpeedDirectDisplay.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TotalTrafficDisplay, v => v.txtTotalTrafficDisplay.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ToggleConnectionCmd, v => v.btnToggleConnection).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SmartConnectionCmd, v => v.menuBestConnection).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.QuickConnectionCmd, v => v.menuQuickConnection).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RefreshAvailabilityCmd, v => v.btnRefreshConnectionHealth).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableTun, v => v.togEnableTun.IsChecked).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.SystemProxySelected, v => v.cmbSystemProxy.SelectedIndex).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedRouting, v => v.cmbRoutings2.SelectedItem).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                var strData = interaction.Input;
                await AvaUtils.SetClipboardData(this, strData);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.PasswordInputInteraction.RegisterHandler(async interaction =>
            {
                var result = await PasswordInputAsync();
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.DispatcherRefreshIconInteraction.RegisterHandler(interaction =>
            {
                Dispatcher.UIThread.Post(RefreshIcon, DispatcherPriority.Default);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);
        });

        //spEnableTun.IsVisible = (Utils.IsWindows() || AppHandler.Instance.IsAdministrator);

        if (Utils.IsNonWindows() && cmbSystemProxy.Items.IsReadOnly == false)
        {
            cmbSystemProxy.Items.RemoveAt(cmbSystemProxy.Items.Count - 1);
        }

        // Because this view has not yet been initialized when DispatcherRefreshIconInteraction is first called.
        RefreshIcon();
    }

    private void RefreshIcon()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow.Icon = AvaUtils.GetAppIcon(_config.SystemProxyItem.SysProxyType);
            var iconslist = TrayIcon.GetIcons(Application.Current);
            iconslist[0].Icon = desktop.MainWindow.Icon;
            TrayIcon.SetIcons(Application.Current, iconslist);
        }
    }

    private async Task<string?> PasswordInputAsync()
    {
        var dialog = new SudoPasswordInputView();
        var obj = await DialogHost.Show(dialog);

        var password = obj?.ToString();
        if (password.IsNullOrEmpty())
        {
            togEnableTun.IsChecked = false;
            return password;
        }

        AppManager.Instance.LinuxSudoPwd = password;
        return password;
    }

    private void TxtRunningServerDisplay_Tapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        ViewModel?.TestServerAvailability();
    }
}

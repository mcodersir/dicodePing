using Avalonia.Layout;
using ServiceLib.Services;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private readonly CoreStoreUpdateService _coreStore = new();
    private readonly Dictionary<string, CoreStoreRowUi> _storeRows = new(StringComparer.Ordinal);
    private List<CoreStoreItemStatus> _storeItems = [];
    private Button? _storeCheckButton;
    private Button? _storeUpdateAllButton;
    private TextBlock? _storeSummary;
    private bool _storeBusy;
    private Border? _coreUpdatesCard;
    private Action? _selectUpdatesCategory;

    private sealed record CoreStoreRowUi(
        Border Card,
        TextBlock VersionLabel,
        TextBlock Badge,
        ProgressBar Progress,
        TextBlock ProgressLabel,
        Button ActionButton);

    private Border BuildCoreStoreCard()
    {
        var summary = new TextBlock
        {
            Name = "modulesCoreStoreSummary",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.82,
            Text = FoxUi.T(
                "بروزرسانی مستقل هسته‌ها و قوانین ایران با بررسی SHA-256 در پوشهٔ قابل‌نوشتن، بدون نیاز به دانلود دوبارهٔ کل برنامه.",
                "Update cores and Iran routing rules independently with SHA-256 verification into writable app storage, without redownloading the app."),
        };
        _storeSummary = summary;

        var checkBtn = new Button
        {
            Name = "modulesCoreStoreCheck",
            Content = FoxUi.T("بررسی نسخهٔ هسته‌ها", "Check core updates"),
        };
        var updateAllBtn = new Button
        {
            Name = "modulesCoreStoreUpdateAll",
            Content = FoxUi.T("بروزرسانی همه", "Update all"),
            IsEnabled = false,
        };
        _storeCheckButton = checkBtn;
        _storeUpdateAllButton = updateAllBtn;

        checkBtn.Click += async (_, _) => await RefreshCoreStoreAsync(checkRemote: true);
        updateAllBtn.Click += async (_, _) => await UpdateAllCoresAsync();

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        checkBtn.Margin = new Thickness(0, 0, 8, 6);
        updateAllBtn.Margin = new Thickness(0, 0, 8, 6);
        actions.Children.Add(checkBtn);
        actions.Children.Add(updateAllBtn);

        var list = new StackPanel { Name = "modulesCoreStoreList", Spacing = 8 };
        foreach (var item in CoreStoreUpdateService.CreateCatalog())
        {
            var row = CreateStoreRow(item);
            _storeRows[item.Id] = row;
            list.Children.Add(row.Card);
        }

        var container = new StackPanel { Spacing = 8, Children = { summary, actions, list } };
        var card = Card("⬇", "بروزرسانی هسته‌ها و قوانین مسیر", "Core & routing updates",
            "مدیریت Play-Store‌مانند هسته‌های Xray، sing-box، Aether، Usque، Mihomo و قوانین ایران.",
            "Play-Store-style manager for Xray, sing-box, Aether, Usque, Mihomo, and GeoSite/GeoIP.",
            container);
        card.Name = "modulesCoreStoreCard";
        _coreUpdatesCard = card;

        AttachedToVisualTree += async (_, _) =>
        {
            if (_storeItems.Count == 0)
                await RefreshCoreStoreAsync(checkRemote: false);
        };
        return card;
    }

    private CoreStoreRowUi CreateStoreRow(CoreStoreItemStatus item)
    {
        var title = new TextBlock
        {
            Text = FoxUi.T(item.TitleFa, item.TitleEn),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        var subtitle = new TextBlock
        {
            Text = FoxUi.T(item.SubtitleFa, item.SubtitleEn),
            Classes = { "DicodeCaption" },
            Opacity = 0.78,
            TextWrapping = TextWrapping.Wrap,
        };
        var versionLabel = new TextBlock
        {
            Name = $"modulesStoreVersion_{item.Id}",
            Classes = { "DicodeCaption" },
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap,
        };
        var badge = new TextBlock
        {
            Name = $"modulesStoreBadge_{item.Id}",
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        var progress = new ProgressBar
        {
            Name = $"modulesStoreProgress_{item.Id}",
            Minimum = 0,
            Maximum = 100,
            Height = 6,
            IsVisible = false,
        };
        var progressLabel = new TextBlock
        {
            Name = $"modulesStoreProgressLabel_{item.Id}",
            FontSize = 11.5,
            Opacity = 0.78,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        var actionBtn = new Button
        {
            Name = $"modulesStoreAction_{item.Id}",
            Content = FoxUi.T("نصب / بروزرسانی", "Install / Update"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        actionBtn.Click += async (_, _) => await InstallSingleCoreAsync(item.Id);

        var left = new StackPanel { Spacing = 3, Children = { title, subtitle, versionLabel, badge, progress, progressLabel } };
        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 10,
            Children = { left, actionBtn },
        };
        Grid.SetColumn(actionBtn, 1);

        var rowCard = new Border
        {
            Classes = { "DicodeCard" },
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(12),
            Child = rowGrid,
        };
        return new CoreStoreRowUi(rowCard, versionLabel, badge, progress, progressLabel, actionBtn);
    }

    internal async Task RefreshCoreStoreAsync(bool checkRemote)
    {
        if (_storeBusy) return;
        _storeBusy = true;
        SetStoreButtonsEnabled(false);
        if (_storeSummary is not null && checkRemote)
        {
            _storeSummary.Text = FoxUi.T("در حال بررسی آخرین نسخهٔ هسته‌ها و قوانین…", "Checking latest versions for cores and rules…");
        }

        try
        {
            _storeItems = await _coreStore.InspectAllAsync(_config, checkRemote, _config.CheckUpdateItem.CheckPreReleaseUpdate, CancellationToken.None);
            RenderStoreItems();
        }
        catch (Exception ex)
        {
            Logging.SaveLog("CoreStore refresh failed", ex);
            if (_storeSummary is not null)
                _storeSummary.Text = FoxUi.T("بررسی نسخه کامل نشد. اتصال اینترنت را بررسی کنید.", "Could not check core updates. Check your connection.");
        }
        finally
        {
            _storeBusy = false;
            SetStoreButtonsEnabled(true);
            RenderStoreItems();
        }
    }

    private async Task InstallSingleCoreAsync(string id)
    {
        if (_storeBusy) return;
        var item = _storeItems.FirstOrDefault(x => x.Id == id);
        if (item is null) return;

        _storeBusy = true;
        SetStoreButtonsEnabled(false);
        await RunStoreInstallAsync(item);
        _storeBusy = false;
        SetStoreButtonsEnabled(true);
        RenderStoreItems();
    }

    private async Task UpdateAllCoresAsync()
    {
        if (_storeBusy) return;
        var targets = _storeItems.Where(x => x.State is CoreStoreState.UpdateAvailable or CoreStoreState.NotInstalled).ToList();
        if (targets.Count == 0) return;

        _storeBusy = true;
        SetStoreButtonsEnabled(false);
        foreach (var item in targets)
        {
            await RunStoreInstallAsync(item);
        }
        _storeBusy = false;
        SetStoreButtonsEnabled(true);
        RenderStoreItems();
    }

    private async Task RunStoreInstallAsync(CoreStoreItemStatus item)
    {
        if (!_storeRows.TryGetValue(item.Id, out var row))
            return;

        item.State = CoreStoreState.Downloading;
        item.ProgressPercent = 0;
        item.StatusNote = null;
        row.Progress.Value = 0;
        row.Progress.IsVisible = true;
        row.ProgressLabel.IsVisible = true;
        row.ProgressLabel.Text = FoxUi.T("در حال آماده‌سازی دانلود…", "Preparing download…");
        RenderStoreRow(item, row);

        var active = 1;
        try
        {
            await _coreStore.InstallOrUpdateAsync(item, _config, new Progress<CoreStoreProgress>(p =>
            {
                if (Volatile.Read(ref active) == 0) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (Volatile.Read(ref active) == 0) return;
                    item.State = p.Verifying ? CoreStoreState.Verifying : CoreStoreState.Downloading;
                    item.ProgressPercent = p.Percent;
                    row.Progress.IsVisible = true;
                    row.Progress.Value = p.Percent;
                    row.ProgressLabel.IsVisible = true;
                    row.ProgressLabel.Text = p.Verifying
                        ? FoxUi.T("در حال بررسی SHA-256 و جایگزینی…", "Verifying SHA-256 and installing…")
                        : p.Detail;
                    RenderStoreRow(item, row);
                });
            }), CancellationToken.None);

            Interlocked.Exchange(ref active, 0);
            item.State = CoreStoreState.UpToDate;
            item.ProgressPercent = 0;
            row.Progress.IsVisible = false;
            row.Progress.Value = 0;
            row.ProgressLabel.IsVisible = false;
            row.ProgressLabel.Text = string.Empty;
            item.StatusNote = string.IsNullOrWhiteSpace(item.ExpectedSha256)
                ? FoxUi.T("نصب و راستی‌آزمایی ساختار فایل با موفقیت انجام شد.", "Installed and verified archive integrity.")
                : FoxUi.T("نصب و تأیید SHA-256 با موفقیت انجام شد.", "Installed and verified via SHA-256.");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref active, 0);
            Logging.SaveLog($"CoreStore install failed ({item.Id})", ex);
            item.State = CoreStoreState.Error;
            item.ProgressPercent = 0;
            row.Progress.IsVisible = false;
            row.Progress.Value = 0;
            row.ProgressLabel.IsVisible = true;
            row.ProgressLabel.Text = string.IsNullOrWhiteSpace(ex.Message)
                ? FoxUi.T("دریافت یا راستی‌آزمایی انجام نشد.", "Download or verification failed.")
                : ex.Message;
            item.StatusNote = ex.Message;
        }
        RenderStoreRow(item, row);
    }

    private void RenderStoreItems()
    {
        var updatableCount = 0;
        foreach (var item in _storeItems)
        {
            if (item.State == CoreStoreState.UpdateAvailable)
                updatableCount++;
            if (_storeRows.TryGetValue(item.Id, out var row))
                RenderStoreRow(item, row);
        }

        if (_storeUpdateAllButton is not null)
            _storeUpdateAllButton.IsEnabled = !_storeBusy && _storeItems.Any(x => x.State is CoreStoreState.UpdateAvailable or CoreStoreState.NotInstalled);

        if (_storeSummary is not null)
        {
            _storeSummary.Text = updatableCount > 0
                ? FoxUi.T($"{updatableCount} مورد آمادهٔ بروزرسانی است.", $"{updatableCount} update(s) available.")
                : FoxUi.T("وضعیت هسته‌ها و قوانین در پوشهٔ قابل‌نوشتن بررسی شد.", "Checked core and routing statuses in writable runtime storage.");
        }
    }

    private void RenderStoreRow(CoreStoreItemStatus item, CoreStoreRowUi row)
    {
        var installed = string.IsNullOrWhiteSpace(item.InstalledVersion) || item.InstalledVersion is "0.0.0" or "v0.0.0"
            ? FoxUi.T("نصب‌نشده", "Not installed")
            : item.InstalledVersion;
        var latestCandidate = string.IsNullOrWhiteSpace(item.LatestVersion) || item.LatestVersion is "0.0.0" or "v0.0.0"
            ? (item.PinnedVersion is not ("0.0.0" or "v0.0.0") ? item.PinnedVersion : null)
            : item.LatestVersion;
        var latest = string.IsNullOrWhiteSpace(latestCandidate) ? "—" : latestCandidate;
        row.VersionLabel.Text = FoxUi.T($"نصب‌شده: {installed}  |  جدیدترین: {latest}", $"Installed: {installed}  |  Latest: {latest}");

        row.Badge.Text = item.State switch
        {
            CoreStoreState.UpToDate => FoxUi.T("به‌روز", "Up to date"),
            CoreStoreState.UpdateAvailable => FoxUi.T("بروزرسانی موجود", "Update available"),
            CoreStoreState.NotInstalled => FoxUi.T("نصب‌نشده", "Not installed"),
            CoreStoreState.Checking => FoxUi.T("در حال بررسی…", "Checking…"),
            CoreStoreState.Downloading => FoxUi.T("در حال دریافت…", "Downloading…"),
            CoreStoreState.Verifying => FoxUi.T("در حال راستی‌آزمایی…", "Verifying…"),
            CoreStoreState.Error => FoxUi.T("خطا در نصب", "Install failed"),
            _ => "",
        };

        if (item.State is CoreStoreState.UpToDate or CoreStoreState.UpdateAvailable or CoreStoreState.NotInstalled or CoreStoreState.Checking)
        {
            row.Progress.IsVisible = false;
            row.Progress.Value = 0;
            row.ProgressLabel.IsVisible = false;
            row.ProgressLabel.Text = string.Empty;
        }
        else if (item.State == CoreStoreState.Error)
        {
            row.Progress.IsVisible = false;
            row.Progress.Value = 0;
            row.ProgressLabel.IsVisible = !string.IsNullOrWhiteSpace(item.StatusNote);
            row.ProgressLabel.Text = item.StatusNote ?? string.Empty;
        }

        row.ActionButton.IsEnabled = !_storeBusy && item.State is not (CoreStoreState.Downloading or CoreStoreState.Verifying or CoreStoreState.Checking);
        row.ActionButton.Content = item.State switch
        {
            CoreStoreState.NotInstalled => FoxUi.T("نصب", "Install"),
            CoreStoreState.UpdateAvailable => FoxUi.T("بروزرسانی", "Update"),
            _ => FoxUi.T("نصب مجدد", "Reinstall"),
        };
    }

    private void SetStoreButtonsEnabled(bool enabled)
    {
        if (_storeCheckButton is not null) _storeCheckButton.IsEnabled = enabled;
        if (_storeUpdateAllButton is not null) _storeUpdateAllButton.IsEnabled = enabled && _storeItems.Any(x => x.State is CoreStoreState.UpdateAvailable or CoreStoreState.NotInstalled);
        foreach (var row in _storeRows.Values)
            row.ActionButton.IsEnabled = enabled;
    }

    internal async Task OpenCoreUpdatesSectionAsync()
    {
        _selectUpdatesCategory?.Invoke();
        _coreUpdatesCard?.BringIntoView();
        await RefreshCoreStoreAsync(checkRemote: true);
    }
}

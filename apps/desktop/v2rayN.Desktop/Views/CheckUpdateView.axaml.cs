using System.Net;
using System.Net.Http;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class CheckUpdateView : ReactiveUserControl<CheckUpdateViewModel>
{
    // The Settings tab and toolbar dialog share one optional-core operation.
    // Leaving either surface must not cancel an in-progress download.
    private static CancellationTokenSource? _optionalCoreDownload;
    private static event Action? OptionalDownloadChanged;
    private static string _optionalResult = "";
    private static double? _optionalPercent;
    private static readonly HashSet<string> SelectedOptionalCores = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CheckBox Choice, TextBlock Status)> _coreRows = new();
    private bool _renderingChoices;

    public CheckUpdateView()
    {
        InitializeComponent();
        guidedHeading.Text = FoxUi.T("به‌روزرسانی گام‌به‌گام برنامه", "Guided app update");
        stepLabel1.Text = FoxUi.T("۱. بررسی نسخه", "1. Check version");
        stepLabel2.Text = FoxUi.T("۲. مشاهده تغییرات", "2. Release notes");
        stepLabel3.Text = FoxUi.T("۳. دانلود و SHA-256", "3. Download & SHA-256");
        stepLabel4.Text = FoxUi.T("۴. نصب و راه‌اندازی مجدد", "4. Install & restart");
        btnGuidedRetry.Content = FoxUi.T("تلاش مجدد", "Retry");
        btnOpenCoreStore.Content = FoxUi.T("به‌روزرسانی هسته‌ها در ماژول‌ها", "Core updates in Modules");
        updatesHeading.Text = FoxUi.T("بررسی گروهی اجزا و قوانین", "Batch component updates");
        updateVersion.Text = FoxUi.T($"نسخهٔ فعلی: {Utils.GetVersionInfo()}", $"Installed version: {Utils.GetVersionInfo()}");
        componentHeading.Text = FoxUi.T("موارد قابل بررسی", "Components");
        btnCheckOnly.Content = FoxUi.T("فقط بررسی", "Check only");
        btnCheckUpdate.Content = FoxUi.T("نصب به‌روزرسانی", "Install updates");
        manualDownloads.Content = FoxUi.T("دانلود رسمی", "Official downloads");
        togEnableCheckPreReleaseUpdate.Content = FoxUi.T("شامل نسخه‌های آزمایشی", "Include prereleases");
        optionalCoreHeading.Text = FoxUi.T("هسته‌های اختیاری", "Optional cores");
        optionalCoreDescription.Text = FoxUi.T(
            "هسته‌های موردنیاز را انتخاب کنید. اگر فایل جداگانه موجود نباشد، بستهٔ مشترک دریافت می‌شود اما فقط موارد انتخابی نصب می‌شوند.",
            "Select the cores you need. If individual files are unavailable, the shared bundle is downloaded but only selected cores are installed.");
        optionalCoreButton.Content = FoxUi.T("دریافت انتخاب‌شده‌ها", "Download selected");
        optionalCancelButton.Content = FoxUi.T("لغو دریافت", "Cancel download");
        optionalCoreButton.Click += DownloadOptionalCores;
        optionalCancelButton.Click += (_, _) =>
        {
            if (_optionalCoreDownload is null || _optionalCoreDownload.IsCancellationRequested)
                return;
            _optionalCoreDownload.Cancel();
            _optionalPercent = null;
            _optionalResult = FoxUi.T("در حال لغو دریافت…", "Canceling the download…");
            OptionalDownloadChanged?.Invoke();
        };
        manualDownloads.Click += (_, _) => ProcUtils.ProcessStart("https://github.com/mcodersir/dicodePing/releases/latest");
        AttachedToVisualTree += (_, _) =>
        {
            OptionalDownloadChanged += RenderOptionalState;
            RenderOptionalState();
            RenderGuidedState();
        };
        DetachedFromVisualTree += (_, _) => OptionalDownloadChanged -= RenderOptionalState;

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(x => x.ViewModel).Subscribe(vm => DataContext = vm).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableCheckPreReleaseUpdate, v => v.togEnableCheckPreReleaseUpdate.IsChecked).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckOnlyCmd, v => v.btnCheckOnly).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckUpdateCmd, v => v.btnCheckUpdate).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GuidedAppNextCmd, v => v.btnGuidedNext).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GuidedAppRetryCmd, v => v.btnGuidedRetry).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OpenCoreUpdatesCmd, v => v.btnOpenCoreStore).DisposeWith(disposables);
            this.WhenAnyValue(x => x.ViewModel!.IsUpdating).Subscribe(_ => RenderOptionalState()).DisposeWith(disposables);
            this.WhenAnyValue(
                    x => x.ViewModel!.GuidedAppStep,
                    x => x.ViewModel!.HasGuidedAppUpdate,
                    x => x.ViewModel!.IsGuidedAppBusy,
                    x => x.ViewModel!.GuidedAppNotes)
                .Subscribe(_ => RenderGuidedState())
                .DisposeWith(disposables);
        });
    }

    private void RenderGuidedState()
    {
        var vm = ViewModel;
        var step = vm?.GuidedAppStep ?? 1;
        var hasNotes = !string.IsNullOrWhiteSpace(vm?.GuidedAppNotes);
        guidedNotesBox.IsVisible = hasNotes;
        guidedProgress.IsVisible = step == 3 || (step == 4 && vm?.GuidedAppPercent > 0);
        guidedPackage.IsVisible = !string.IsNullOrWhiteSpace(vm?.GuidedAppPackage);
        guidedProgressLabel.IsVisible = !string.IsNullOrWhiteSpace(vm?.GuidedAppProgressText);

        var pills = new[] { stepPill1, stepPill2, stepPill3, stepPill4 };
        for (var i = 0; i < pills.Length; i++)
        {
            var active = (i + 1) == step;
            var done = (i + 1) < step;
            pills[i].Opacity = active ? 1.0 : done ? 0.85 : 0.55;
        }

        btnGuidedNext.Content = step switch
        {
            2 when vm?.HasGuidedAppUpdate == true => FoxUi.T("دانلود و راستی‌آزمایی SHA-256", "Download & verify SHA-256"),
            3 => FoxUi.T("در حال دریافت…", "Downloading…"),
            4 => FoxUi.T("نصب و راه‌اندازی مجدد", "Install & restart"),
            _ => FoxUi.T("بررسی نسخهٔ جدید", "Check for update"),
        };
    }

    private void AddCoreRow(string id, string name)
    {
        var label = new TextBlock { Text = name, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.78 };
        var choice = new CheckBox
        {
            Content = new StackPanel { Children = { label, status } },
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            MinHeight = 42
        };
        Avalonia.Automation.AutomationProperties.SetName(choice, name);
        choice.IsCheckedChanged += (_, _) =>
        {
            if (_renderingChoices) return;
            if (choice.IsChecked == true) SelectedOptionalCores.Add(id);
            else SelectedOptionalCores.Remove(id);
            _optionalResult = "";
            OptionalDownloadChanged?.Invoke();
        };
        optionalCoreList.Children.Add(choice);
        _coreRows.Add(id, (choice, status));
    }

    private void RenderOptionalState()
    {
        var busy = _optionalCoreDownload is not null;
        var updating = ViewModel?.IsUpdating == true;
        btnCheckOnly.IsEnabled = !busy;
        btnCheckUpdate.IsEnabled = !busy;
        optionalCancelButton.IsVisible = busy;
        optionalCancelButton.IsEnabled = _optionalCoreDownload?.IsCancellationRequested == false;
        optionalCoreCue.IsVisible = busy && _optionalPercent is null;
        optionalCoreProgress.IsVisible = busy && _optionalPercent is not null;
        optionalCoreProgress.Value = _optionalPercent ?? 0;

        var missingCount = 0;
        try
        {
            if (!busy) ViewModel?.RefreshRuntimeAvailability();
            _renderingChoices = true;
            foreach (var (id, name, installed) in OptionalCoreInstaller.GetCores())
            {
                if (!_coreRows.ContainsKey(id)) AddCoreRow(id, name);
                if (installed) SelectedOptionalCores.Remove(id);
                else missingCount++;
                var (choice, status) = _coreRows[id];
                choice.IsEnabled = !installed && !busy && !updating;
                choice.IsChecked = installed || SelectedOptionalCores.Contains(id);
                status.Text = installed ? FoxUi.T("نصب شده", "Installed") : FoxUi.T("آمادهٔ دریافت", "Available to download");
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Could not read optional core state", ex);
            optionalCoreButton.IsEnabled = false;
            optionalCoreStatus.Text = FoxUi.T("دسترسی به پوشهٔ هسته‌ها ممکن نیست.", "The core folder is inaccessible.");
            return;
        }
        finally { _renderingChoices = false; }

        optionalCoreButton.IsEnabled = !busy && !updating && SelectedOptionalCores.Count > 0;
        optionalCoreStatus.Text = !string.IsNullOrEmpty(_optionalResult) ? _optionalResult
            : missingCount == 0 ? FoxUi.T("همهٔ هسته‌های اختیاری نصب هستند.", "All optional cores are installed.")
            : SelectedOptionalCores.Count == 0 ? FoxUi.T("برای شروع، یک یا چند هسته را انتخاب کنید.", "Select one or more cores to begin.")
            : FoxUi.T($"{SelectedOptionalCores.Count} مورد انتخاب شده", $"{SelectedOptionalCores.Count} selected");
    }

    private async void DownloadOptionalCores(object? sender, RoutedEventArgs args)
    {
        if (_optionalCoreDownload is not null || SelectedOptionalCores.Count == 0 || ViewModel?.IsUpdating == true)
            return;

        var selected = SelectedOptionalCores.ToArray();
        using var cancellation = new CancellationTokenSource();
        _optionalCoreDownload = cancellation;
        _optionalPercent = null;
        _optionalResult = FoxUi.T("در حال پیدا کردن فایل‌های سازگار…", "Looking for compatible files…");
        OptionalDownloadChanged?.Invoke();

        try
        {
            await OptionalCoreInstaller.InstallAsync(selected, new Progress<OptionalCoreInstaller.DownloadProgress>(value =>
            {
                if (!ReferenceEquals(_optionalCoreDownload, cancellation) || cancellation.IsCancellationRequested)
                    return;
                _optionalPercent = value.Verifying ? null : Math.Floor(value.Percent);
                _optionalResult = value.Verifying
                    ? FoxUi.T("در حال بررسی و آماده‌سازی فایل‌ها…", "Verifying and preparing the files…")
                    : value.Shared
                        ? FoxUi.T($"در حال دریافت بستهٔ مشترک… {_optionalPercent}٪", $"Downloading shared bundle… {_optionalPercent}%")
                        : FoxUi.T($"در حال دریافت موارد انتخابی… {_optionalPercent}٪", $"Downloading selected cores… {_optionalPercent}%");
                OptionalDownloadChanged?.Invoke();
            }), cancellation.Token);
            _optionalResult = FoxUi.T("هسته‌های انتخابی نصب شدند.", "The selected cores are installed.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _optionalResult = FoxUi.T("دریافت لغو شد؛ چیزی تغییر نکرد.", "Download canceled; nothing was changed.");
        }
        catch (PlatformNotSupportedException)
        {
            _optionalResult = FoxUi.T("بستهٔ جداگانه برای این دستگاه ارائه نشده است.", "A separate bundle is not offered for this platform.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or HttpRequestException { StatusCode: HttpStatusCode.NotFound })
        {
            Logging.SaveLog("Optional core bundle not found", ex);
            _optionalResult = FoxUi.T("بسته‌ای برای این نسخه پیدا نشد. صفحهٔ دانلود رسمی را بررسی کنید.",
                "No bundle was found for this version. Check official downloads.");
        }
        catch (InvalidDataException ex)
        {
            Logging.SaveLog("Optional core bundle validation failed", ex);
            _optionalResult = FoxUi.T("اعتبار بسته تأیید نشد و نصب نشد.", "The bundle could not be verified and was not installed.");
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Optional core installation failed", ex);
            _optionalResult = FoxUi.T("دریافت کامل نشد. اتصال و فضای دیسک را بررسی کنید و دوباره تلاش کنید.",
                "Download did not finish. Check your connection and free disk space, then retry.");
        }
        finally
        {
            _optionalCoreDownload = null;
            _optionalPercent = null;
            OptionalDownloadChanged?.Invoke();
        }
    }
}

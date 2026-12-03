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

    public CheckUpdateView()
    {
        InitializeComponent();
        updatesHeading.Text = FoxUi.T("به‌روزرسانی برنامه و هسته‌ها", "App and core updates");
        updateVersion.Text = FoxUi.T($"نسخهٔ فعلی: {Utils.GetVersionInfo()}", $"Installed version: {Utils.GetVersionInfo()}");
        componentHeading.Text = FoxUi.T("موارد قابل بررسی", "Components");
        btnCheckOnly.Content = FoxUi.T("فقط بررسی", "Check only");
        btnCheckUpdate.Content = FoxUi.T("نصب به‌روزرسانی", "Install updates");
        manualDownloads.Content = FoxUi.T("دانلود رسمی", "Official downloads");
        togEnableCheckPreReleaseUpdate.Content = FoxUi.T("شامل نسخه‌های آزمایشی", "Include prereleases");
        optionalCoreHeading.Text = FoxUi.T("هسته‌های اختیاری", "Optional cores");
        optionalCoreDescription.Text = FoxUi.T(
            "بستهٔ سازگار با همین نسخهٔ برنامه دریافت می‌شود. هسته‌های موجود جایگزین نمی‌شوند.",
            "Downloads the bundle for this app version without replacing installed cores.");

        optionalCoreButton.Click += DownloadOptionalCores;
        manualDownloads.Click += (_, _) => ProcUtils.ProcessStart("https://github.com/mcodersir/dicodePing/releases/latest");
        AttachedToVisualTree += (_, _) =>
        {
            OptionalDownloadChanged += RenderOptionalState;
            RenderOptionalState();
        };
        DetachedFromVisualTree += (_, _) => OptionalDownloadChanged -= RenderOptionalState;

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(x => x.ViewModel).Subscribe(vm => DataContext = vm).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableCheckPreReleaseUpdate, v => v.togEnableCheckPreReleaseUpdate.IsChecked).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckOnlyCmd, v => v.btnCheckOnly).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckUpdateCmd, v => v.btnCheckUpdate).DisposeWith(disposables);
            this.WhenAnyValue(x => x.ViewModel!.IsUpdating).Subscribe(_ => RenderOptionalState()).DisposeWith(disposables);
        });
    }

    private void RenderOptionalState()
    {
        var busy = _optionalCoreDownload is not null;
        btnCheckOnly.IsEnabled = !busy;
        btnCheckUpdate.IsEnabled = !busy;
        string[] missing = [];
        if (!busy)
        {
            try
            {
                ViewModel?.RefreshRuntimeAvailability();
                missing = OptionalCoreInstaller.MissingCores();
            }
            catch (Exception ex)
            {
                Logging.SaveLog("Could not read optional core state", ex);
                optionalCoreButton.IsEnabled = false;
                optionalCoreStatus.Text = FoxUi.T("دسترسی به پوشهٔ هسته‌ها ممکن نیست.", "The core folder is inaccessible.");
                return;
            }
        }

        optionalCoreButton.IsEnabled = busy
            ? _optionalCoreDownload?.IsCancellationRequested == false
            : missing.Length > 0 && ViewModel?.IsUpdating != true;
        optionalCoreButton.Content = busy
            ? FoxUi.T("لغو دریافت", "Cancel download")
            : FoxUi.T("دریافت هسته‌های اختیاری", "Download optional cores");
        optionalProgressHost.IsVisible = busy;
        optionalCoreSkeleton.IsVisible = busy && _optionalPercent is null && GlassAppearance.IsEnabled;
        optionalCoreProgress.IsVisible = !optionalCoreSkeleton.IsVisible;
        optionalCoreProgress.Value = _optionalPercent ?? 0;
        optionalCoreProgress.IsIndeterminate = _optionalPercent is null;
        optionalCoreStatus.Text = !string.IsNullOrEmpty(_optionalResult) ? _optionalResult
            : missing.Length == 0 ? FoxUi.T("همهٔ هسته‌های اختیاری نصب هستند.", "All optional cores are installed.")
            : FoxUi.T($"نصب نشده: {string.Join(", ", missing)}", $"Not installed: {string.Join(", ", missing)}");
    }

    private async void DownloadOptionalCores(object? sender, RoutedEventArgs args)
    {
        if (_optionalCoreDownload is not null)
        {
            _optionalCoreDownload.Cancel();
            _optionalResult = FoxUi.T("در حال لغو دریافت…", "Canceling the download…");
            OptionalDownloadChanged?.Invoke();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _optionalCoreDownload = cancellation;
        _optionalPercent = null;
        _optionalResult = FoxUi.T("در حال پیدا کردن بستهٔ سازگار…", "Looking for the matching bundle…");
        OptionalDownloadChanged?.Invoke();

        try
        {
            await OptionalCoreInstaller.InstallAsync(new Progress<double>(value =>
            {
                if (!ReferenceEquals(_optionalCoreDownload, cancellation) || cancellation.IsCancellationRequested)
                    return;
                value = Math.Floor(value);
                if (_optionalPercent == value) return;
                _optionalPercent = value;
                _optionalResult = value < 90
                    ? FoxUi.T($"در حال دریافت بسته… {Math.Round(value / 0.9)}٪", $"Downloading… {Math.Round(value / 0.9)}%")
                    : FoxUi.T("در حال بررسی و آماده‌سازی فایل‌ها…", "Verifying and preparing the files…");
                OptionalDownloadChanged?.Invoke();
            }), cancellation.Token);
            _optionalResult = FoxUi.T("هسته‌های اختیاری نصب شدند.", "Optional cores installed.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _optionalResult = FoxUi.T("دریافت لغو شد.", "Download canceled.");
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

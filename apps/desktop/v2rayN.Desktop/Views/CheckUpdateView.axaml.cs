using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class CheckUpdateView : ReactiveUserControl<CheckUpdateViewModel>
{
    private CancellationTokenSource? _optionalCoreDownload;

    public CheckUpdateView()
    {
        InitializeComponent();
        optionalCoreButton.Content = FoxUi.T("دریافت هسته‌های اختیاری", "Download optional cores");
        optionalCoreButton.Click += DownloadOptionalCores;
        DetachedFromVisualTree += (_, _) => _optionalCoreDownload?.Cancel();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.CheckUpdateModels, v => v.lstCheckUpdates.ItemsSource).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.EnableCheckPreReleaseUpdate, v => v.togEnableCheckPreReleaseUpdate.IsChecked).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckOnlyCmd, v => v.btnCheckOnly).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckUpdateCmd, v => v.btnCheckUpdate).DisposeWith(disposables);
        });
    }

    private async void DownloadOptionalCores(object? sender, RoutedEventArgs args)
    {
        if (_optionalCoreDownload is not null)
        {
            _optionalCoreDownload.Cancel();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _optionalCoreDownload = cancellation;
        optionalCoreButton.Content = FoxUi.T("لغو دانلود", "Cancel download");
        optionalCoreStatus.Text = "";
        optionalCoreProgress.Value = 0;
        optionalCoreProgress.IsVisible = true;
        optionalCoreProgress.IsIndeterminate = true;
        try
        {
            await OptionalCoreInstaller.InstallAsync(new Progress<double>(value =>
            {
                optionalCoreProgress.IsIndeterminate = false;
                optionalCoreProgress.Value = value;
            }), cancellation.Token);
            optionalCoreStatus.Text = FoxUi.T("هسته‌های اختیاری آماده‌اند.", "Optional cores are ready.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            optionalCoreStatus.Text = FoxUi.T("دانلود لغو شد.", "Download canceled.");
        }
        catch (Exception error)
        {
            Logging.SaveLog("Optional core installation failed", error);
            optionalCoreStatus.Text = FoxUi.T("دریافت هسته‌ها کامل نشد. دوباره تلاش کنید.", "Optional core installation failed. Retry the download.");
        }
        finally
        {
            _optionalCoreDownload = null;
            optionalCoreProgress.IsVisible = false;
            optionalCoreButton.Content = FoxUi.T("دریافت هسته‌های اختیاری", "Download optional cores");
        }
    }
}

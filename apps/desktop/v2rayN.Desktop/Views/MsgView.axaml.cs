using System.Collections.Specialized;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class MsgView : ReactiveUserControl<MsgViewModel>
{
    public MsgView()
    {
        InitializeComponent();
        btnSafeConnectionReport.IsEnabled = ConnectionReportSave.IsAvailable;

        this.WhenActivated(disposables =>
        {
            lstLog.ItemsSource = ViewModel?.LogItems;
            this.Bind(ViewModel, vm => vm.MsgFilter, v => v.cmbMsgFilter.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoRefresh, v => v.togAutoRefresh.IsChecked).DisposeWith(disposables);

            if (ViewModel?.LogItems is { } logItems)
            {
                logItems.CollectionChanged += LogItems_CollectionChanged;
                disposables.Add(new UnsubscribeDisposable(() => logItems.CollectionChanged -= LogItems_CollectionChanged));
            }
            ScrollToEnd();
        });
    }

    private void LogItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && (togScrollToEnd.IsChecked ?? true))
        {
            ScrollToEnd();
        }
    }

    private void ScrollToEnd()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ViewModel?.LogItems.Count > 0)
            {
                lstLog.ScrollIntoView(ViewModel.LogItems[^1]);
            }
        }, DispatcherPriority.Background);
    }

    public void ClearMsg()
    {
        ViewModel?.Clear();
    }

    private sealed class UnsubscribeDisposable(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private async void menuMsgViewCopyAll_Click(object? sender, RoutedEventArgs e)
    {
        var lines = ViewModel?.LogItems
            .Select(item => $"{item.Time} {item.Level}  {item.Content}") ?? [];
        await AvaUtils.SetClipboardData(this, string.Join(Environment.NewLine, lines));
    }

    private async void ExportConnectionReport_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button) await ConnectionReportSave.SaveAsync(button);
    }

    private async void ExportDiagnostics_Click(object? sender, RoutedEventArgs e)
    {
        try {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null) return;
            var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions {
                SuggestedFileName = $"DicodePing-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss-fff}.zip",
                DefaultExtension = "zip"
            });
            if (file is null) return;
            await using var output = await file.OpenWriteAsync();
            await Task.Run(() =>
            {
                Logging.Flush();
                ServiceLib.Services.DiagnosticArchive.Write(output);
            });
        } catch (Exception error) { Logging.SaveLog("Export diagnostics", error); }
    }

    private void menuMsgViewClear_Click(object? sender, RoutedEventArgs e)
    {
        ClearMsg();
    }
}

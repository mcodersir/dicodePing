using Avalonia.Platform.Storage;
using ServiceLib.Services;

namespace v2rayN.Desktop.Common;

/// <summary>Shared explicit Save action for Logs and Modules; no upload or background collection.</summary>
internal static class ConnectionReportSave
{
    internal static bool IsAvailable => DesktopModuleManager.Instance.CanExportPrivateReport;

    internal static async Task SaveAsync(Button button)
    {
        if (!button.IsEnabled) return;
        var storage = TopLevel.GetTopLevel(button)?.StorageProvider;
        if (storage is null || !storage.CanSave) return;

        string Caption(string key) => ResUI.ResourceManager.GetString(key, ResUI.Culture) ?? key;
        button.IsEnabled = false;
        try
        {
            var result = await DesktopModuleManager.Instance.ExportPrivateReportAsync(WriteAsync);
            if (result == DesktopReportExportOutcome.Saved)
                NoticeManager.Instance.Enqueue(Caption("DicodeExportConnectionReportSaved"), NoticeSeverity.Success);
            else if (result == DesktopReportExportOutcome.Failed)
                NoticeManager.Instance.Enqueue(Caption("DicodeExportConnectionReportFailed"), NoticeSeverity.Error);
        }
        finally { button.IsEnabled = IsAvailable; }

        async Task<bool> WriteAsync()
        {
            using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Caption("DicodeExportConnectionReport"),
                SuggestedFileName = "DicodePing-connection-report.zip",
                DefaultExtension = "zip",
                ShowOverwritePrompt = true,
                FileTypeChoices = [new("ZIP") { Patterns = ["*.zip"] }],
            });
            if (file is null) return false;

            // Build the small, allowlisted archive before writing user-selected storage.
            using var report = await Task.Run(() =>
            {
                using var buffer = new MemoryStream();
                ConnectionReportArchive.Write(buffer);
                return new MemoryStream(buffer.ToArray(), writable: false);
            });
            await using (var output = await file.OpenWriteAsync())
            {
                if (output.CanSeek)
                {
                    output.SetLength(0);
                    output.Position = 0;
                }
                await report.CopyToAsync(output);
            }
            return true;
        }
    }
}

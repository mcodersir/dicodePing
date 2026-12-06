using System.IO.Compression;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using ServiceLib.Services;
using v2rayN.Desktop.Views;

internal static class DesktopPrivateReportSmoke
{
    internal static void Verify(Window owner, Button modules, Action<Func<bool>> wait)
    {
        var slot = typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new Exception("Pinned Avalonia headless storage seam not found");
        var old = slot.GetValue(owner);
        var logs = new Window { Content = new MsgView() };
        var baseline = ExportCount();
        int opened = 0, writes = 0;
        var pending = new TaskCompletionSource<IStorageFile?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = Make<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanSave" => true,
            "SaveFilePickerAsync" => Open((FilePickerSaveOptions)args![0]!),
            _ => throw new InvalidOperationException(method.Name),
        });
        Stream? saved = null;
        var file = Make<IStorageFile>((method, _) => method.Name switch
        {
            "OpenWriteAsync" => Task.FromResult(OpenWrite()),
            "Dispose" => null,
            _ => throw new InvalidOperationException(method.Name),
        });

        try
        {
            slot.SetValue(owner, provider);
            slot.SetValue(logs, provider);
            logs.Show();
            var logButton = logs.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "btnSafeConnectionReport");
            Click(modules);
            wait(() => opened == 1 && !modules.IsEnabled);
            Click(logButton);
            wait(() => logButton.IsEnabled);
            if (opened != 1 || writes != 0) throw new Exception("Concurrent report buttons must not open another picker");
            pending.SetResult(null);
            wait(() => modules.IsEnabled);
            if (writes != 0 || ExportCount() != baseline) throw new Exception("Cancelled report must not write or record success");

            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(logButton);
            wait(() => opened == 2 && !logButton.IsEnabled);
            pending.SetResult(file);
            wait(() => logButton.IsEnabled && ExportCount() == baseline + 1);
            if (writes != 1 || saved is not MemoryStream bytes)
                throw new Exception("The actual Logs report button must finish one write");
            using var archive = new ZipArchive(new MemoryStream(bytes.ToArray()));
            if (!archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(["manifest.json", "connection-health.tsv", "README.txt"]))
                throw new Exception("Only allowlisted entries belong in the explicit connection report");
            Console.WriteLine("PASS actual Modules and Logs private report buttons share one picker, cancellation and allowlisted ZIP output");
        }
        finally
        {
            logs.Close();
            slot.SetValue(owner, old);
        }

        Task<IStorageFile?> Open(FilePickerSaveOptions options)
        {
            if (options.SuggestedFileName != "DicodePing-connection-report.zip")
                throw new Exception("Unexpected report save type");
            opened++;
            return pending.Task;
        }
        Stream OpenWrite()
        {
            writes++;
            return saved = new MemoryStream();
        }
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static int ExportCount() => DesktopModuleManager.Instance.ReadHealth().Count(x =>
            x.Module == DesktopConnectionModule.DiagnosticReport && x.Status == DesktopModuleHealth.Completed);
    }

    private static T Make<T>(Func<MethodInfo, object?[]?, object?> invoke) where T : class
    {
        var service = DispatchProxy.Create<T, ProviderProxy>();
        ((ProviderProxy)(object)service).Handler = invoke;
        return service;
    }

    public class ProviderProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?>? Handler { get; set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Handler!(targetMethod!, args);
    }
}

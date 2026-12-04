using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using v2rayN.Desktop.Views;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NLog.Config;
using NLog.Targets;
using ServiceLib.Common;

internal static class DicodePackagingPrivacySmoke
{
    internal static void Run()
    {
        VerifyOptionalCoreArchive();
        VerifyOptionalCoreControls();
        VerifyPersistentLogPrivacy();
    }

    private static void VerifyOptionalCoreArchive()
    {
        var temp = Directory.CreateTempSubdirectory("dicode-runtime-proof-");
        try
        {
            var install = typeof(v2rayN.Desktop.Views.MainWindow).Assembly.GetType("v2rayN.Desktop.Common.OptionalCoreInstaller")!
                .GetMethod("InstallSelectedAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
            var payloads = new Dictionary<string, byte[]>();
            var current = Path.Combine(temp.FullName, "mihomo", Utils.GetExeName("mihomo"));
            Directory.CreateDirectory(Path.GetDirectoryName(current)!);
            File.WriteAllText(current, "previous core");
            payloads.Add("optional-aether", CreateArchive("aether"));
            payloads.Add("optional-sing-box", CreateArchive("sing_box"));
            payloads.Add("optional-cores", CreateArchive("aether", "sing_box", "mihomo"));
            using var handler = new OptionalFixture(payloads);
            using var client = new HttpClient(handler);
            void Install(string[] folders, Action<double, bool, bool> progress, CancellationToken token = default) =>
                Task.Run(async () => await (Task)install.Invoke(null,
                    [temp.FullName, "5.1.3", "linux-x64", new HashSet<string>(folders), client, progress, token])!)
                    .GetAwaiter().GetResult();

            using var cancellation = new CancellationTokenSource();
            try
            {
                Install(["aether", "sing_box", "mihomo"], (_, _, preparing) => { if (preparing) cancellation.Cancel(); }, cancellation.Token);
                throw new InvalidDataException("A canceled optional download installed uncommitted content.");
            }
            catch (OperationCanceledException) { }
            if (Directory.EnumerateDirectories(temp.FullName).Count() != 1 || File.ReadAllText(current) != "previous core")
                throw new InvalidDataException("Cancellation did not clean staging or changed the existing core.");

            handler.Requests.Clear();
            Install(["sing_box", "mihomo"], (_, shared, _) =>
                { if (shared) throw new InvalidDataException("An available individual archive incorrectly used the shared bundle."); });
            if (!handler.Requests.SequenceEqual(new[] { "optional-sing-box" }) ||
                !File.Exists(Path.Combine(temp.FullName, "sing_box", Utils.GetExeName("sing-box"))) ||
                Directory.Exists(Path.Combine(temp.FullName, "aether")) || File.ReadAllText(current) != "previous core")
                throw new InvalidDataException("An individual download did not install exactly the selected missing core.");

            Directory.Delete(Path.Combine(temp.FullName, "sing_box"), true);
            payloads.Remove("optional-aether");
            handler.Requests.Clear();
            var usedShared = false;
            Install(["aether"], (_, shared, _) => usedShared |= shared);
            if (!usedShared || !handler.Requests.SequenceEqual(new[] { "optional-cores" }) ||
                !File.Exists(Path.Combine(temp.FullName, "aether", Utils.GetExeName("aether"))) ||
                File.ReadAllText(current) != "previous core" || Directory.EnumerateDirectories(temp.FullName).Count() != 2)
                throw new InvalidDataException("The legacy bundle did not limit installation to selected missing cores.");
            Console.WriteLine("PASS selected core archive, shared fallback, cancellation cleanup and installed-core preservation");
        }
        finally { temp.Delete(true); }
    }

    private static byte[] CreateArchive(params string[] folders)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var folder in folders)
            {
                var executable = Utils.GetExeName(folder == "sing_box" ? "sing-box" : folder);
                using var writer = new StreamWriter(zip.CreateEntry($"{folder}/{executable}").Open());
                writer.Write("optional-core fixture");
            }
        }
        return bytes.ToArray();
    }

    private sealed class OptionalFixture(Dictionary<string, byte[]> payloads) : HttpMessageHandler
    {
        private const string Prefix = "DicodePing-5.1.3-linux-x64-";
        private const string Release = "https://github.com/mcodersir/dicodePing/releases/download/v5.1.3/";
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            if (uri.Host == "api.github.com")
            {
                var assets = payloads.Select(pair => new
                {
                    name = $"{Prefix}{pair.Key}.zip",
                    size = pair.Value.Length,
                    digest = $"sha256:{Convert.ToHexString(SHA256.HashData(pair.Value))}",
                    browser_download_url = $"{Release}{Prefix}{pair.Key}.zip",
                });
                var json = JsonSerializer.Serialize(new { tag_name = "v5.1.3", draft = false, prerelease = false, assets });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
            }
            var key = Path.GetFileNameWithoutExtension(uri.AbsolutePath)[Prefix.Length..];
            Requests.Add(key);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payloads[key]) });
        }
    }

    private static void VerifyOptionalCoreControls()
    {
        using var root = new TestDataDirectory();
        var type = typeof(CheckUpdateView);
        var transfer = type.GetField("_optionalCoreDownload", BindingFlags.Static | BindingFlags.NonPublic)!;
        var render = type.GetMethod("RenderOptionalState", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var view = new CheckUpdateView { FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var window = new Window { Width = 320, Height = 680, Content = view };
        using var token = new CancellationTokenSource();
        try
        {
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var list = view.FindControl<StackPanel>("optionalCoreList")!;
            var download = view.FindControl<Button>("optionalCoreButton")!;
            var cancel = view.FindControl<Button>("optionalCancelButton")!;
            var choices = list.Children.OfType<CheckBox>().ToList();
            if (choices.Count != 3 || download.IsEnabled || cancel.IsVisible || choices.Any(c => c.Bounds.Width > 320))
                throw new InvalidDataException("Optional core selection did not fit or had unexpected initial controls.");
            var choice = choices.First(c => c.IsEnabled);
            choice.IsChecked = true;
            if (!download.IsEnabled)
                throw new InvalidDataException("The selected core did not enable the download action.");
            transfer.SetValue(null, token);
            render.Invoke(view, null);
            if (download.IsEnabled || choice.IsEnabled || !cancel.IsVisible || !cancel.IsEnabled)
                throw new InvalidDataException("The active download did not expose a distinct cancellation action.");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!token.IsCancellationRequested || cancel.IsEnabled)
                throw new InvalidDataException("The cancellation action did not stop the transfer once.");
            transfer.SetValue(null, null);
            render.Invoke(view, null);
            choice.IsChecked = false;
            if (download.IsEnabled || cancel.IsVisible)
                throw new InvalidDataException("Selection controls did not reset after cancellation.");
            Console.WriteLine("PASS 320px RTL optional core selection and cancellation controls");
        }
        finally
        {
            transfer.SetValue(null, null);
            window.Close();
        }
    }

    private sealed class TestDataDirectory : IDisposable
    {
        private readonly string? _original = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dicode-optional-ui-");

        public TestDataDirectory() => Environment.SetEnvironmentVariable("DICODE_DATA_DIR", _root.FullName);
        public void Dispose()
        {
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", _original);
            _root.Delete(true);
        }
    }

    private static void VerifyPersistentLogPrivacy()
    {
        var previous = LogManager.Configuration;
        var target = new MemoryTarget { Layout = "${message}" };
        var settings = new LoggingConfiguration();
        settings.AddRule(LogLevel.Debug, LogLevel.Fatal, target);
        try
        {
            LogManager.Configuration = settings;
            const string privateValue = "fixture-private-context-not-for-persistence";
            Logging.SaveLog(privateValue);
            Logging.SaveLog(privateValue, new TimeoutException(privateValue));
            if (target.Logs.Count != 2 || target.Logs.Any(line => line.Contains(privateValue, StringComparison.Ordinal)) ||
                !target.Logs.Any(line => line.Contains("timed out", StringComparison.Ordinal)))
                throw new InvalidDataException("Persistent logging did not retain safe event categories only.");
            Console.WriteLine("PASS persistent logs omit caller and exception details");
        }
        finally { LogManager.Configuration = previous; }
    }
}

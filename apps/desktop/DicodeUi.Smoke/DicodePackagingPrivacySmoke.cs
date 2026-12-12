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
        VerifyOptionalCoreReleasePin();
        VerifyOptionalCoreControls();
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
                    [temp.FullName, "5.1.3", "linux-x64", new HashSet<string>(folders), client, progress, token, null])!)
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

    private static void VerifyOptionalCoreReleasePin()
    {
        const string rc = "v5.1.3-rc.2";
        var install = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Common.OptionalCoreInstaller")!
            .GetMethod("InstallSelectedAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var payloads = new Dictionary<string, byte[]> { ["optional-aether"] = CreateArchive("aether") };

        void Test(string? pin, string requestedTag, string? metadataTag = null, bool? prerelease = false, bool draft = false,
            string? downloadTag = null, bool badDigest = false, bool succeeds = false, int expectRequests = 1)
        {
            var temp = Directory.CreateTempSubdirectory("dicode-runtime-pin-proof-");
            try
            {
                using var handler = new OptionalFixture(payloads, requestedTag)
                {
                    MetadataTag = metadataTag, Prerelease = prerelease, Draft = draft,
                    DownloadTag = downloadTag, BadDigest = badDigest,
                };
                using var client = new HttpClient(handler);
                var arguments = new object?[]
                {
                    temp.FullName, "5.1.3", "linux-x64", new HashSet<string> { "aether" },
                    client, (Action<double, bool, bool>)((_, _, _) => { }), CancellationToken.None, pin,
                };
                var installed = false;
                try
                {
                    Task.Run(async () => await (Task)install.Invoke(null, arguments)!).GetAwaiter().GetResult();
                    installed = true;
                }
                catch (InvalidDataException) when (!succeeds) { }
                if (installed != succeeds ||
                    File.Exists(Path.Combine(temp.FullName, "aether", Utils.GetExeName("aether"))) != succeeds ||
                    handler.RequestUrls.Count != expectRequests ||
                    (!succeeds && Directory.EnumerateFileSystemEntries(temp.FullName).Any()))
                    throw new InvalidDataException("A release pin did not enforce the exact tag, state, or ZIP digest.");
            }
            finally { temp.Delete(true); }
        }

        Test(null, "v5.1.3", succeeds: true, expectRequests: 2);
        Test("v5.1.3", "v5.1.3", succeeds: true, expectRequests: 2);
        Test(rc, rc, prerelease: true, succeeds: true, expectRequests: 2);
        Test(rc, rc, metadataTag: "v5.1.3", prerelease: true);
        Test(rc, rc, metadataTag: "v5.1.3-rc.3", prerelease: true);
        Test(rc, rc, metadataTag: "v5.1.4-rc.2", prerelease: true);
        Test(rc, rc, prerelease: false);
        Test(rc, rc, prerelease: null);
        Test(rc, rc, prerelease: true, draft: true);
        Test(rc, rc, prerelease: true, downloadTag: "v5.1.3");
        Test(rc, rc, prerelease: true, badDigest: true, expectRequests: 2);
        Test(null, "v5.1.3", prerelease: true);
        foreach (var invalid in new[] { "", "latest", "v5.1.4", "v5.1.4-rc.2", "v5.1.3-rc.0", "v5.1.3-rc.02",
            "v5.1.3-rc.٢", "v5.1.3-rc2", "v5.1.3-rc.2?redirect", "v5.1.3-rc.2/path" })
            Test(invalid, rc, prerelease: true, expectRequests: 0);
        Console.WriteLine("PASS exact Desktop RC metadata pin, stable default, prerelease flags, URL, and SHA-256");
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

    private sealed class OptionalFixture(Dictionary<string, byte[]> payloads, string requestedTag = "v5.1.3") : HttpMessageHandler
    {
        private const string Prefix = "DicodePing-5.1.3-linux-x64-";
        private const string Downloads = "https://github.com/mcodersir/dicodePing/releases/download/";
        public string? MetadataTag { get; init; }
        public string? DownloadTag { get; init; }
        public bool? Prerelease { get; init; } = false;
        public bool Draft { get; init; }
        public bool BadDigest { get; init; }
        public List<string> Requests { get; } = [];
        public List<Uri> RequestUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            RequestUrls.Add(uri);
            if (uri.Host == "api.github.com")
            {
                if (uri.AbsoluteUri != $"https://api.github.com/repos/mcodersir/dicodePing/releases/tags/{requestedTag}")
                    throw new InvalidOperationException("The optional runtime installer looked up a different release.");
                var assets = payloads.Select(pair => new
                {
                    name = $"{Prefix}{pair.Key}.zip",
                    size = pair.Value.Length,
                    digest = $"sha256:{(BadDigest ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(pair.Value)))}",
                    browser_download_url = $"{Downloads}{DownloadTag ?? requestedTag}/{Prefix}{pair.Key}.zip",
                });
                var release = new Dictionary<string, object>
                {
                    ["tag_name"] = MetadataTag ?? requestedTag, ["draft"] = Draft, ["assets"] = assets,
                };
                if (Prerelease.HasValue)
                    release.Add("prerelease", Prerelease.Value);
                var json = JsonSerializer.Serialize(release);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
            }
            var key = Path.GetFileNameWithoutExtension(uri.AbsolutePath)[Prefix.Length..];
            if (uri.AbsoluteUri != $"{Downloads}{requestedTag}/{Prefix}{key}.zip")
                throw new InvalidOperationException("The optional runtime installer contacted a different download host or tag.");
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
            if (choices.Count != 4 || download.IsEnabled || cancel.IsVisible || choices.Any(c => c.Bounds.Width > 320))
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

    internal static void VerifyPersistentLogPrivacy()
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

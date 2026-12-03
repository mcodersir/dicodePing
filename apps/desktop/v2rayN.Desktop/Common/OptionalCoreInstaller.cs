using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace v2rayN.Desktop.Common;

internal static class OptionalCoreInstaller
{
    private static readonly SemaphoreSlim InstallLock = new(1, 1);
    private static readonly string[] CoreFolders = ["aether", "sing_box", "mihomo"];
    private static readonly IReadOnlyDictionary<string, string> Binaries = new Dictionary<string, string>
    { ["aether"] = "aether", ["sing_box"] = "sing-box", ["mihomo"] = "mihomo" };

    internal static string[] MissingCores() => Binaries
        .Where(pair => !File.Exists(Path.Combine(Utils.GetBinPath(""), pair.Key, Utils.GetExeName(pair.Value))))
        .Select(pair => pair.Value).ToArray();

    private const long MaximumDownload = 256L * 1024 * 1024;
    private const long MaximumExtractedSize = 512L * 1024 * 1024;

    internal static async Task InstallAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var binDirectory = Utils.GetBinPath("");
        var staging = Path.Combine(binDirectory, $".optional-{Guid.NewGuid():N}");
        await InstallLock.WaitAsync(cancellationToken);
        try
        {
            var platform = (OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.ProcessArchitecture) switch
            {
                (true, false, Architecture.X64) => "windows-x64",
                (false, true, Architecture.X64) => "macos-x64",
                (false, true, Architecture.Arm64) => "macos-arm64",
                (false, false, Architecture.X64) when OperatingSystem.IsLinux() => "linux-x64",
                _ => throw new PlatformNotSupportedException(),
            };
            var version = typeof(OptionalCoreInstaller).Assembly.GetName().Version!.ToString(3);
            var assetName = $"DicodePing-{version}-{platform}-optional-cores.zip";
            var releaseUrl = $"https://github.com/mcodersir/dicodePing/releases/download/v{version}/{assetName}";
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(8) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DicodePing", version));
            using var release = JsonDocument.Parse(await http.GetStringAsync(
                $"https://api.github.com/repos/mcodersir/dicodePing/releases/tags/v{version}", cancellationToken));
            var metadata = release.RootElement;
            if (metadata.GetProperty("tag_name").GetString() != $"v{version}" ||
                metadata.GetProperty("draft").GetBoolean() || metadata.GetProperty("prerelease").GetBoolean())
                throw new InvalidDataException("A matching stable runtime release is required.");
            var asset = metadata.GetProperty("assets").EnumerateArray()
                .SingleOrDefault(x => x.GetProperty("name").GetString() == assetName);
            if (asset.ValueKind == JsonValueKind.Undefined)
                throw new FileNotFoundException("No optional runtime package exists for this release and platform.");
            var digest = asset.GetProperty("digest").GetString() ?? "";
            var length = asset.GetProperty("size").GetInt64();
            if (asset.GetProperty("browser_download_url").GetString() != releaseUrl ||
                length is <= 0 or > MaximumDownload ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71)
                throw new InvalidDataException("Invalid optional runtime release metadata.");

            Directory.CreateDirectory(staging);
            var package = Path.Combine(staging, "download.zip");
            using (var response = await http.GetAsync(releaseUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var remote = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var local = File.Create(package);
                using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[128 * 1024];
                long downloaded = 0;
                for (int count; (count = await remote.ReadAsync(buffer, cancellationToken)) > 0;)
                {
                    if ((downloaded += count) > length)
                        throw new InvalidDataException("Optional runtime download exceeds its expected length.");
                    sha256.AppendData(buffer, 0, count);
                    await local.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    progress.Report(downloaded * 90d / length);
                }

                if (downloaded != length ||
                    !Convert.ToHexString(sha256.GetHashAndReset()).Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Optional runtime download failed its SHA-256 verification.");
            }

            var extraction = Path.Combine(staging, "runtime");
            await ExtractAsync(package, extraction, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            InstallMissingFolders(extraction, binDirectory);
            progress.Report(100);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            finally
            {
                InstallLock.Release();
            }
        }
    }

    private static async Task ExtractAsync(string package, string staging, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(package);
        if (archive.Entries.Count > 2048)
            throw new InvalidDataException("Too many entries in the optional runtime archive.");
        var root = Path.GetFullPath(staging);
        if (!Path.EndsInDirectorySeparator(root))
            root += Path.DirectorySeparatorChar;
        long totalLength = 0;
        foreach (var entry in archive.Entries)
        {
            var segments = entry.FullName.Split('/');
            if (segments.Length < 2 || !CoreFolders.Contains(segments[0]) ||
                segments.Any(part => part.Length == 0 || part is "." or ".." ||
                    part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains('\\') || part.Contains(':')) ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                entry.Length > MaximumExtractedSize - totalLength)
                throw new InvalidDataException("Invalid file path, type or size in the optional runtime archive.");
            totalLength += entry.Length;

            var target = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
            // A canonical, separator-delimited root also protects this boundary
            // if the supported archive layout or segment checks change later.
            if (!target.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException("Archive entry is outside the runtime staging directory.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = entry.Open();
            await using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(destination, cancellationToken);
            if (!OperatingSystem.IsWindows() && ((entry.ExternalAttributes >> 16) & 0x49) != 0)
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void InstallMissingFolders(string extraction, string binDirectory)
    {
        foreach (var (folder, binary) in Binaries)
        {
            if (!File.Exists(Path.Combine(extraction, folder, Utils.GetExeName(binary))))
                throw new InvalidDataException($"Missing executable for optional runtime: {folder}");
        }

        var pending = new List<(string Source, string Target)>();
        foreach (var (folder, binary) in Binaries)
        {
            var target = Path.Combine(binDirectory, folder);
            if (File.Exists(Path.Combine(target, Utils.GetExeName(binary))))
                continue;
            if (File.Exists(target) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
                throw new IOException($"Optional runtime folder already contains files: {folder}");
            pending.Add((Path.Combine(extraction, folder), target));
        }

        foreach (var (source, target) in pending)
        {
            if (Directory.Exists(target))
                Directory.Delete(target);
            Directory.Move(source, target);
        }
    }
}

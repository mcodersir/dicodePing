using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace v2rayN.Desktop.Common;

internal static class OptionalCoreInstaller
{
    private static readonly SemaphoreSlim InstallLock = new(1, 1);
    private static readonly IReadOnlyDictionary<string, string> Binaries = new Dictionary<string, string>
    { ["aether"] = "aether", ["usque"] = "usque", ["sing_box"] = "sing-box", ["mihomo"] = "mihomo" };

    internal static IEnumerable<(string Id, string Name, bool Installed)> GetCores() =>
        Binaries.Select(pair => (pair.Key, pair.Key switch
            {
                "aether" => "Aether (WARP + Psiphon)",
                "usque" => "Usque (WARP MASQUE)",
                "mihomo" => "Mihomo",
                _ => pair.Value
            },
            File.Exists(Path.Combine(Utils.GetBinPath(""), pair.Key, Utils.GetExeName(pair.Value)))));

    private const long MaximumDownload = 256L * 1024 * 1024;
    private const long MaximumExtractedSize = 512L * 1024 * 1024;
    private const string ReleaseTagMetadata = "DicodeOptionalCoreReleaseTag";
    private readonly record struct ReleaseReference(string Tag, bool Prerelease);
    private sealed record Payload(string Url, long Length, string Digest, HashSet<string> Folders, bool Shared);
    internal sealed record DownloadProgress(double Percent, bool Shared, bool Verifying);

    internal static async Task InstallAsync(
        IEnumerable<string> selected, IProgress<DownloadProgress> progress, CancellationToken cancellationToken)
    {
        var requested = selected.ToHashSet(StringComparer.Ordinal);
        if (requested.Count == 0 || !requested.All(Binaries.ContainsKey))
            throw new ArgumentException("Select at least one supported optional runtime.", nameof(selected));

        var platform = (OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.ProcessArchitecture) switch
        {
            (true, false, Architecture.X64) => "windows-x64",
            (true, false, Architecture.X86) => "windows-x86",
            (false, true, Architecture.X64) => "macos-x64",
            (false, true, Architecture.Arm64) => "macos-arm64",
            (false, false, Architecture.X64) when OperatingSystem.IsLinux() => "linux-x64",
            _ => throw new PlatformNotSupportedException(),
        };
        var assembly = typeof(OptionalCoreInstaller).Assembly;
        var version = assembly.GetName().Version!.ToString(3);
        var pin = ReadCompiledTag(assembly);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DicodePing", version));
        await InstallSelectedAsync(Utils.GetBinPath(""), version, platform, requested, http,
            (percent, shared, verifying) => progress.Report(new(percent, shared, verifying)), cancellationToken, pin);
    }

    private static string? ReadCompiledTag(Assembly assembly)
    {
        var pins = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(item => item.Key == ReleaseTagMetadata).ToArray();
        return pins.Length switch
        {
            0 => null,
            1 when pins[0].Value is { } value => value,
            _ => throw new InvalidDataException("Invalid optional runtime release pin in this build."),
        };
    }

    private static ReleaseReference ResolveRelease(string version, string? compiledTag)
    {
        if (!Version.TryParse(version, out var assemblyVersion) || assemblyVersion.Build < 0 ||
            assemblyVersion.Revision >= 0 || assemblyVersion.ToString(3) != version)
            throw new InvalidDataException("Invalid optional runtime application version.");

        var stable = $"v{version}";
        if (compiledTag is null || string.Equals(compiledTag, stable, StringComparison.Ordinal))
            return new(stable, false);

        var prefix = $"{stable}-rc.";
        if (!compiledTag.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException("Optional runtime prerelease pin does not match this build.");
        var number = compiledTag.AsSpan(prefix.Length);
        if (number.IsEmpty || number.Length > 9 || number[0] is < '1' or > '9')
            throw new InvalidDataException("Invalid optional runtime prerelease number.");
        foreach (var digit in number)
            if (digit is < '0' or > '9')
                throw new InvalidDataException("Invalid optional runtime prerelease number.");

        return new(compiledTag, true);
    }

    private static async Task InstallSelectedAsync(
        string binDirectory, string version, string platform, HashSet<string> requested,
        HttpClient http, Action<double, bool, bool> report, CancellationToken cancellationToken, string? compiledTag)
    {
        var expectedRelease = ResolveRelease(version, compiledTag);
        var staging = Path.Combine(binDirectory, $".optional-{Guid.NewGuid():N}");
        await InstallLock.WaitAsync(cancellationToken);
        try
        {
            requested.RemoveWhere(folder => File.Exists(Path.Combine(binDirectory, folder, Utils.GetExeName(Binaries[folder]))));
            if (requested.Count == 0) return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(8));
            var token = timeout.Token;
            using var release = JsonDocument.Parse(await http.GetStringAsync(
                $"https://api.github.com/repos/mcodersir/dicodePing/releases/tags/{expectedRelease.Tag}", token).ConfigureAwait(false));
            var payloads = MakePlan(release.RootElement, expectedRelease, version, platform, requested);
            var total = payloads.Sum(p => p.Length);
            var extraction = Path.Combine(staging, "runtime");
            Directory.CreateDirectory(staging);
            var package = Path.Combine(staging, "download.zip");
            var downloaded = 0L;
            foreach (var payload in payloads)
            {
                report(downloaded * 100d / total, payload.Shared, false);
                await DownloadAsync(http, payload, package, bytes =>
                    report((downloaded + bytes) * 100d / total, payload.Shared, false), token).ConfigureAwait(false);
                downloaded += payload.Length;
                report(downloaded * 100d / total, payload.Shared, true);
                await ExtractSelectedAsync(package, extraction, payload.Folders, requested, token).ConfigureAwait(false);
                File.Delete(package);
            }
            // Cancellation is accepted until every selected archive has been verified and staged.
            token.ThrowIfCancellationRequested();
            InstallMissingFolders(extraction, binDirectory, requested);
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

    private static List<Payload> MakePlan(JsonElement metadata, ReleaseReference expectedRelease, string version,
        string platform, HashSet<string> requested)
    {
        if (metadata.ValueKind != JsonValueKind.Object ||
            !metadata.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
            tag.GetString() != expectedRelease.Tag ||
            !metadata.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
            !metadata.TryGetProperty("prerelease", out var prerelease) ||
            prerelease.ValueKind != (expectedRelease.Prerelease ? JsonValueKind.True : JsonValueKind.False))
            throw new InvalidDataException("The optional runtime release does not match this build.");

        var assets = metadata.GetProperty("assets").EnumerateArray().ToArray();
        Payload? Find(string suffix, HashSet<string> folders, bool shared)
        {
            var name = $"DicodePing-{version}-{platform}-{suffix}.zip";
            var url = $"https://github.com/mcodersir/dicodePing/releases/download/{expectedRelease.Tag}/{name}";
            var asset = assets.SingleOrDefault(x => x.GetProperty("name").GetString() == name);
            if (asset.ValueKind == JsonValueKind.Undefined) return null;
            var digest = asset.GetProperty("digest").GetString() ?? "";
            var length = asset.GetProperty("size").GetInt64();
            if (asset.GetProperty("browser_download_url").GetString() != url ||
                length is <= 0 or > MaximumDownload ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 ||
                !digest.Skip(7).All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid optional runtime release metadata.");
            return new(url, length, digest[7..], folders, shared);
        }

        var separate = requested.Order(StringComparer.Ordinal)
            .Select(folder => Find($"optional-{Binaries[folder]}", [folder], false)).ToArray();
        if (separate.All(p => p is not null))
            return separate.Select(p => p!).ToList();

        var bundle = Find("optional-cores", Binaries.Keys.ToHashSet(StringComparer.Ordinal), true);
        return bundle is not null ? [bundle] :
            throw new FileNotFoundException("No optional runtime package exists for this release and platform.");
    }

    private static async Task DownloadAsync(
        HttpClient http, Payload payload, string path, Action<long> report, CancellationToken token)
    {
        using var response = await http.GetAsync(payload.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var remote = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var local = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long downloaded = 0;
        var lastPercent = -1;
        for (int count; (count = await remote.ReadAsync(buffer, token).ConfigureAwait(false)) > 0;)
        {
            if ((downloaded += count) > payload.Length)
                throw new InvalidDataException("Optional runtime download exceeds its expected length.");
            sha256.AppendData(buffer, 0, count);
            await local.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            var percent = (int)(downloaded * 100 / payload.Length);
            if (lastPercent != percent) report(downloaded);
            lastPercent = percent;
        }

        if (downloaded != payload.Length ||
            !Convert.ToHexString(sha256.GetHashAndReset()).Equals(payload.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Optional runtime download failed its SHA-256 verification.");
    }

    private static async Task ExtractSelectedAsync(string package, string staging, HashSet<string> allowed,
        HashSet<string> selected, CancellationToken cancellationToken)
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
            cancellationToken.ThrowIfCancellationRequested();
            var segments = entry.FullName.Split('/');
            if (segments.Length < 2 || !allowed.Contains(segments[0]) ||
                segments.Any(part => part.Length == 0 || part is "." or ".." ||
                    part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains('\\') || part.Contains(':')) ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                entry.Length > MaximumExtractedSize - totalLength)
                throw new InvalidDataException("Invalid file path, type or size in the optional runtime archive.");
            totalLength += entry.Length;
            if (!selected.Contains(segments[0])) continue;

            var target = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
            // A canonical, separator-delimited root also protects this boundary
            // if the supported archive layout or segment checks change later.
            if (!target.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException("Archive entry is outside the runtime staging directory.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = entry.Open();
            await using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows() && ((entry.ExternalAttributes >> 16) & 0x49) != 0)
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void InstallMissingFolders(string extraction, string binDirectory, HashSet<string> selected)
    {
        foreach (var (folder, binary) in Binaries.Where(pair => selected.Contains(pair.Key)))
        {
            if (!File.Exists(Path.Combine(extraction, folder, Utils.GetExeName(binary))))
                throw new InvalidDataException($"Missing executable for optional runtime: {folder}");
        }

        var pending = new List<(string Source, string Target)>();
        foreach (var (folder, binary) in Binaries.Where(pair => selected.Contains(pair.Key)))
        {
            var target = Path.Combine(binDirectory, folder);
            if (File.Exists(Path.Combine(target, Utils.GetExeName(binary))))
                continue;
            if (File.Exists(target) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
                throw new IOException($"Optional runtime folder already contains files: {folder}");
            pending.Add((Path.Combine(extraction, folder), target));
        }

        var installed = new Stack<(string Source, string Target)>();
        try
        {
            foreach (var (source, target) in pending)
            {
                if (Directory.Exists(target))
                    Directory.Delete(target);
                Directory.Move(source, target);
                installed.Push((source, target));
            }
        }
        catch
        {
            foreach (var (source, target) in installed)
            {
                try { Directory.Move(target, source); }
                catch (Exception ex) { Logging.SaveLog("Could not roll back optional runtime installation", ex); }
            }
            throw;
        }
    }
}

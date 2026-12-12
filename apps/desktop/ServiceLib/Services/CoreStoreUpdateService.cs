using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;

namespace ServiceLib.Services;

public enum CoreStoreState
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    Checking,
    Downloading,
    Verifying,
    Error,
}

public sealed class CoreStoreItemStatus
{
    public required string Id { get; init; }
    public ECoreType? CoreType { get; init; }
    public bool IsGeo { get; init; }
    public required string TitleFa { get; init; }
    public required string TitleEn { get; init; }
    public required string SubtitleFa { get; init; }
    public required string SubtitleEn { get; init; }
    public string? InstalledVersion { get; set; }
    public string? LatestVersion { get; set; }
    public string? PinnedVersion { get; init; }
    public string? DownloadUrl { get; set; }
    public string? ExpectedSha256 { get; set; }
    public long ExpectedSize { get; set; }
    public List<CoreGeoAsset> GeoAssets { get; set; } = [];
    public CoreStoreState State { get; set; } = CoreStoreState.NotInstalled;
    public double ProgressPercent { get; set; }
    public string? StatusNote { get; set; }
}

public sealed record CoreGeoAsset(string FileName, string DownloadUrl, string? ExpectedSha256, long ExpectedSize);

public sealed record CoreStoreProgress(double Percent, bool Verifying, string Detail);

public sealed record AppReleaseStepInfo(
    string CurrentVersion,
    string? LatestVersion,
    bool HasUpdate,
    string ReleaseNotes,
    string PlatformPackageName,
    string? DownloadUrl,
    string? ExpectedSha256,
    long ExpectedSize);

public sealed class CoreStoreUpdateService
{
    private const long MaxArchiveBytes = 256L * 1024 * 1024;
    private const string GeoLatestReleaseApi = "https://api.github.com/repos/FDeghy/Iran-v2ray-rules/releases/latest";

    public static IReadOnlyList<CoreStoreItemStatus> CreateCatalog()
    {
        static string? Pinned(ECoreType type) => CoreInfoManager.Instance.GetCoreInfo(type)?.PinnedVersion;

        return
        [
            new CoreStoreItemStatus
            {
                Id = "xray",
                CoreType = ECoreType.Xray,
                TitleFa = "هستهٔ Xray",
                TitleEn = "Xray Core",
                SubtitleFa = "هستهٔ اصلی XHTTP، Reality و VLESS",
                SubtitleEn = "Primary core for XHTTP, Reality, and VLESS",
                PinnedVersion = Pinned(ECoreType.Xray),
            },
            new CoreStoreItemStatus
            {
                Id = "sing_box",
                CoreType = ECoreType.sing_box,
                TitleFa = "هستهٔ sing-box",
                TitleEn = "sing-box Core",
                SubtitleFa = "پشتیبانی از TUN، Hysteria2، TUIC و گروه‌ها",
                SubtitleEn = "Supports TUN, Hysteria2, TUIC, and groups",
                PinnedVersion = Pinned(ECoreType.sing_box),
            },
            new CoreStoreItemStatus
            {
                Id = "aether",
                CoreType = ECoreType.aether,
                TitleFa = "هستهٔ Aether",
                TitleEn = "Aether (WARP + Psiphon)",
                SubtitleFa = "زنجیرهٔ Aether + سایفون و عبور CDN Fronting",
                SubtitleEn = "Aether + Psiphon chain and CDN fronting",
                PinnedVersion = Pinned(ECoreType.aether),
            },
            new CoreStoreItemStatus
            {
                Id = "usque",
                CoreType = ECoreType.usque,
                TitleFa = "هستهٔ Usque (MASQUE)",
                TitleEn = "Usque (MASQUE / WARP)",
                SubtitleFa = "هستهٔ سریع MASQUE H3/H2 برای WARP",
                SubtitleEn = "Fast MASQUE H3/H2 runtime for WARP",
                PinnedVersion = Pinned(ECoreType.usque),
            },
            new CoreStoreItemStatus
            {
                Id = "mihomo",
                CoreType = ECoreType.mihomo,
                TitleFa = "هستهٔ Mihomo",
                TitleEn = "Mihomo Core",
                SubtitleFa = "پشتیبانی از قوانین Clash و انتخاب خودکار گره",
                SubtitleEn = "Clash rule groups and automatic node selection",
                PinnedVersion = Pinned(ECoreType.mihomo),
            },
            new CoreStoreItemStatus
            {
                Id = "geo",
                IsGeo = true,
                TitleFa = "قوانین مسیریابی ایران (GeoSite / GeoIP)",
                TitleEn = "Iran Routing Rules (GeoSite / GeoIP)",
                SubtitleFa = "فایل‌های geoip.dat و geosite.dat برای تفکیک هوشمند ایران",
                SubtitleEn = "geoip.dat & geosite.dat for smart Iran routing",
                PinnedVersion = "latest",
            },
        ];
    }

    public async Task<List<CoreStoreItemStatus>> InspectAllAsync(Config config, bool checkRemote, bool includePrerelease, CancellationToken ct)
    {
        var items = CreateCatalog().ToList();
        var updateService = new UpdateService(config, (_, _) => Task.CompletedTask);
        using var http = CreateHttpClient(config);

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            await PopulateLocalAsync(item, updateService);
            if (!checkRemote)
            {
                item.LatestVersion ??= item.PinnedVersion;
                item.State = EvaluateLocalState(item);
                continue;
            }

            try
            {
                if (item.IsGeo)
                    await PopulateRemoteGeoAsync(item, http, ct).ConfigureAwait(false);
                else if (item.CoreType is { } coreType)
                    await PopulateRemoteCoreAsync(item, coreType, includePrerelease, http, ct).ConfigureAwait(false);
                item.State = EvaluateRemoteState(item);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"CoreStore inspect failed ({item.Id})", ex);
                item.LatestVersion ??= item.PinnedVersion;
                item.State = EvaluateLocalState(item);
            }
        }

        return items;
    }

    public async Task InstallOrUpdateAsync(
        CoreStoreItemStatus item,
        Config config,
        IProgress<CoreStoreProgress>? progress,
        CancellationToken ct)
    {
        using var http = CreateHttpClient(config);
        if (string.IsNullOrWhiteSpace(item.DownloadUrl) && item.GeoAssets.Count == 0)
        {
            if (item.IsGeo)
                await PopulateRemoteGeoAsync(item, http, ct).ConfigureAwait(false);
            else if (item.CoreType is { } coreType)
                await PopulateRemoteCoreAsync(item, coreType, config.CheckUpdateItem.CheckPreReleaseUpdate, http, ct).ConfigureAwait(false);
        }

        if (item.IsGeo)
        {
            await InstallGeoAsync(item, http, progress, ct).ConfigureAwait(false);
            return;
        }

        if (item.CoreType is not { } type || string.IsNullOrWhiteSpace(item.DownloadUrl))
            throw new InvalidOperationException("No compatible download URL is available for this platform.");

        var tempArchive = Utils.GetTempPath($"core-{item.Id}-{Guid.NewGuid():N}{GetArchiveExtension(item.DownloadUrl)}");
        var staging = Utils.GetTempPath($"core-stage-{item.Id}-{Guid.NewGuid():N}");
        try
        {
            await DownloadAndVerifyFileAsync(http, item.DownloadUrl, tempArchive, item.ExpectedSha256, item.ExpectedSize, progress, ct).ConfigureAwait(false);
            progress?.Report(new(100, true, "Extracting and verifying runtime..."));

            Directory.CreateDirectory(staging);
            await ExtractArchiveSafelyAsync(tempArchive, staging, ct).ConfigureAwait(false);

            if (CoreManager.Instance.IsRunning)
                await CoreManager.Instance.CoreStop().ConfigureAwait(false);

            var destDir = Utils.GetBinPath("", type.ToString());
            Directory.CreateDirectory(destDir);
            CopyExtractedRuntime(type, staging, destDir);

            if (!string.IsNullOrWhiteSpace(item.LatestVersion))
                WriteVersionStamp(Path.Combine(destDir, "runtime-versions.json"), item.LatestVersion, item.ExpectedSha256);

            item.InstalledVersion = item.LatestVersion ?? item.PinnedVersion;
            item.State = CoreStoreState.UpToDate;
            item.ProgressPercent = 100;
        }
        finally
        {
            TryDeleteFile(tempArchive);
            TryDeleteDirectory(staging);
        }
    }

    public async Task<AppReleaseStepInfo> FetchAppReleaseStepAsync(Config config, bool includePrerelease, CancellationToken ct)
    {
        var current = Utils.GetVersionInfo();
        var core = CoreInfoManager.Instance.GetCoreInfo(ECoreType.v2rayN)
            ?? throw new InvalidOperationException("App update metadata is unavailable.");
        var templateUrl = GetPlatformUrlTemplate(core);
        var platformName = templateUrl is null
            ? "Unsupported"
            : Path.GetFileName(templateUrl.Replace("{0}", current, StringComparison.Ordinal));

        using var http = CreateHttpClient(config);
        var release = await FetchGitHubReleaseAsync(http, core.ReleaseApiUrl, includePrerelease, ct).ConfigureAwait(false);
        if (release is null)
        {
            return new(current, null, false, string.Empty, platformName, null, null, 0);
        }

        var tag = release.TagName?.Trim() ?? string.Empty;
        var versionText = tag.TrimStart('v', 'V');
        var hasUpdate = !string.IsNullOrWhiteSpace(versionText) &&
                        DicodeReleaseOrder.Compare(current, versionText) < 0;

        string? downloadUrl = null;
        string? sha256 = null;
        long size = 0;

        if (templateUrl is not null && !string.IsNullOrWhiteSpace(versionText))
        {
            var expectedUrl = string.Format(templateUrl, versionText);
            var assetName = Path.GetFileName(expectedUrl);
            var asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, assetName, StringComparison.Ordinal));
            if (asset is not null)
            {
                downloadUrl = asset.DownloadUrl;
                sha256 = asset.Sha256;
                size = asset.Size;
                platformName = asset.Name;
            }
            else
            {
                downloadUrl = expectedUrl;
                platformName = assetName;
            }
        }

        return new(
            current,
            versionText,
            hasUpdate,
            release.Body?.Trim() ?? string.Empty,
            platformName,
            downloadUrl,
            sha256,
            size);
    }

    public async Task DownloadAppUpdatePackageAsync(
        Config config,
        AppReleaseStepInfo release,
        string destinationPath,
        IProgress<CoreStoreProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            throw new InvalidOperationException("No compatible update package URL was found.");
        using var http = CreateHttpClient(config);
        await DownloadAndVerifyFileAsync(http, release.DownloadUrl, destinationPath, release.ExpectedSha256, release.ExpectedSize, progress, ct).ConfigureAwait(false);
    }

    private static async Task PopulateLocalAsync(CoreStoreItemStatus item, UpdateService updateService)
    {
        if (item.IsGeo)
        {
            var geoIp = Utils.GetBinPath("geoip.dat");
            var geoSite = Utils.GetBinPath("geosite.dat");
            if (File.Exists(geoIp) && File.Exists(geoSite))
            {
                var stamp = ReadVersionStamp(Utils.GetBinPath("geo-versions.json"));
                item.InstalledVersion = stamp ?? File.GetLastWriteTimeUtc(geoSite).ToString("yyyyMMdd");
            }
            else
            {
                item.InstalledVersion = null;
            }
            return;
        }

        if (item.CoreType is not { } type)
            return;
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        var installed = coreInfo?.CoreExes?.Any(name => File.Exists(Utils.GetBinPath(Utils.GetExeName(name), type.ToString()))) == true;
        if (!installed)
        {
            item.InstalledVersion = null;
            return;
        }

        var version = await updateService.GetCoreVersion(type).ConfigureAwait(false);
        item.InstalledVersion = version != new SemanticVersion(0, 0, 0)
            ? version.ToString()
            : item.PinnedVersion;
    }

    private static async Task PopulateRemoteCoreAsync(CoreStoreItemStatus item, ECoreType type, bool preRelease, HttpClient http, CancellationToken ct)
    {
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        if (coreInfo is null)
            return;

        var template = GetPlatformUrlTemplate(coreInfo);
        if (string.IsNullOrWhiteSpace(template) || string.IsNullOrWhiteSpace(coreInfo.ReleaseApiUrl))
        {
            item.LatestVersion = item.PinnedVersion;
            return;
        }

        var release = await FetchGitHubReleaseAsync(http, coreInfo.ReleaseApiUrl, preRelease, ct).ConfigureAwait(false);
        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
        {
            item.LatestVersion = item.PinnedVersion;
            return;
        }

        var semVer = new SemanticVersion(release.TagName);
        if (semVer == new SemanticVersion(0, 0, 0))
        {
            item.LatestVersion = item.PinnedVersion;
            return;
        }

        var tagWithV = semVer.ToVersionString("v");
        var plainVer = semVer.ToString();
        var formattedUrl = type is ECoreType.sing_box or ECoreType.usque
            ? string.Format(template, tagWithV, plainVer)
            : string.Format(template, tagWithV);
        var assetName = Path.GetFileName(formattedUrl);
        var asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, assetName, StringComparison.OrdinalIgnoreCase));

        item.LatestVersion = plainVer;
        item.DownloadUrl = asset?.DownloadUrl ?? formattedUrl;
        item.ExpectedSha256 = asset?.Sha256;
        item.ExpectedSize = asset?.Size ?? 0;
    }

    private static async Task PopulateRemoteGeoAsync(CoreStoreItemStatus item, HttpClient http, CancellationToken ct)
    {
        var release = await FetchGitHubReleaseAsync(http, GeoLatestReleaseApi, false, ct).ConfigureAwait(false);
        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
        {
            item.LatestVersion = item.PinnedVersion;
            return;
        }

        item.LatestVersion = release.TagName;
        var assets = new List<CoreGeoAsset>();
        foreach (var fileName in new[] { "geoip.dat", "geosite.dat" })
        {
            var asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, fileName, StringComparison.OrdinalIgnoreCase));
            var url = asset?.DownloadUrl ?? string.Format(Global.GeoUrl, Path.GetFileNameWithoutExtension(fileName));
            assets.Add(new CoreGeoAsset(fileName, url, asset?.Sha256, asset?.Size ?? 0));
        }
        item.GeoAssets = assets;
        item.DownloadUrl = assets.FirstOrDefault()?.DownloadUrl;
        item.ExpectedSize = assets.Sum(a => a.ExpectedSize);
    }

    private static CoreStoreState EvaluateLocalState(CoreStoreItemStatus item)
    {
        if (string.IsNullOrWhiteSpace(item.InstalledVersion))
            return CoreStoreState.NotInstalled;
        return CoreStoreState.UpToDate;
    }

    private static CoreStoreState EvaluateRemoteState(CoreStoreItemStatus item)
    {
        if (string.IsNullOrWhiteSpace(item.InstalledVersion))
            return CoreStoreState.NotInstalled;
        if (string.IsNullOrWhiteSpace(item.LatestVersion))
            return CoreStoreState.UpToDate;

        if (item.IsGeo)
        {
            return string.Equals(item.InstalledVersion, item.LatestVersion, StringComparison.OrdinalIgnoreCase)
                ? CoreStoreState.UpToDate
                : CoreStoreState.UpdateAvailable;
        }

        var installed = new SemanticVersion(item.InstalledVersion);
        var latest = new SemanticVersion(item.LatestVersion);
        if (latest == new SemanticVersion(0, 0, 0))
            return CoreStoreState.UpToDate;
        return installed < latest ? CoreStoreState.UpdateAvailable : CoreStoreState.UpToDate;
    }

    private async Task InstallGeoAsync(
        CoreStoreItemStatus item,
        HttpClient http,
        IProgress<CoreStoreProgress>? progress,
        CancellationToken ct)
    {
        var assets = item.GeoAssets.Count > 0
            ? item.GeoAssets
            :
            [
                new CoreGeoAsset("geoip.dat", string.Format(Global.GeoUrl, "geoip"), null, 0),
                new CoreGeoAsset("geosite.dat", string.Format(Global.GeoUrl, "geosite"), null, 0),
            ];

        for (var i = 0; i < assets.Count; i++)
        {
            var asset = assets[i];
            var tempPath = Utils.GetTempPath($"geo-{Guid.NewGuid():N}-{asset.FileName}");
            try
            {
                var stepBase = i * 50d;
                var stepProgress = new Progress<CoreStoreProgress>(p =>
                    progress?.Report(new(stepBase + p.Percent * 0.5, p.Verifying, $"{asset.FileName} · {p.Detail}")));
                await DownloadAndVerifyFileAsync(http, asset.DownloadUrl, tempPath, asset.ExpectedSha256, asset.ExpectedSize, stepProgress, ct).ConfigureAwait(false);
                var target = Utils.GetBinPath(asset.FileName);
                File.Move(tempPath, target, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        if (!string.IsNullOrWhiteSpace(item.LatestVersion))
            WriteVersionStamp(Utils.GetBinPath("geo-versions.json"), item.LatestVersion, null);

        item.InstalledVersion = item.LatestVersion ?? DateTime.UtcNow.ToString("yyyyMMdd");
        item.State = CoreStoreState.UpToDate;
        item.ProgressPercent = 100;
    }

    private static async Task DownloadAndVerifyFileAsync(
        HttpClient http,
        string url,
        string destinationPath,
        string? expectedSha256,
        long expectedSize,
        IProgress<CoreStoreProgress>? progress,
        CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = expectedSize > 0 ? expectedSize : response.Content.Headers.ContentLength ?? 0;
        if (total > MaxArchiveBytes)
            throw new InvalidDataException("Download exceeds maximum allowed size.");

        await using var remote = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var local = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long downloaded = 0;
        var lastPercent = -1;

        while (true)
        {
            var count = await remote.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (count <= 0)
                break;

            downloaded += count;
            if (downloaded > MaxArchiveBytes)
                throw new InvalidDataException("Downloaded payload exceeds maximum size.");
            sha.AppendData(buffer, 0, count);
            await local.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);

            var percent = total > 0 ? Math.Clamp((int)(downloaded * 100 / total), 0, 100) : 0;
            if (percent != lastPercent)
            {
                lastPercent = percent;
                var detail = total > 0
                    ? $"{FormatMb(downloaded)} / {FormatMb(total)} MB · {percent}%"
                    : $"{FormatMb(downloaded)} MB";
                progress?.Report(new(percent, false, detail));
            }
        }

        progress?.Report(new(100, true, "SHA-256 verification..."));
        var digest = Convert.ToHexString(sha.GetHashAndReset());
        if (!string.IsNullOrWhiteSpace(expectedSha256) &&
            !digest.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("SHA-256 checksum verification failed.");
        }
    }

    private static async Task ExtractArchiveSafelyAsync(string archivePath, string stagingDir, CancellationToken ct)
    {
        var lower = archivePath.ToLowerInvariant();
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal))
        {
            FileUtils.DecompressTarFile(archivePath, stagingDir);
            return;
        }
        if (lower.EndsWith(".gz", StringComparison.Ordinal))
        {
            var targetName = Utils.GetExeName("mihomo");
            FileUtils.DecompressFile(archivePath, stagingDir, targetName);
            return;
        }

        var root = Path.GetFullPath(stagingDir);
        if (!Path.EndsInDirectorySeparator(root))
            root += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > 4096)
            throw new InvalidDataException("Too many entries in archive.");

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException("Archive entry escapes staging directory.");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = entry.Open();
            await using var dest = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            await source.CopyToAsync(dest, ct).ConfigureAwait(false);
        }
    }

    private static void CopyExtractedRuntime(ECoreType type, string stagingDir, string destDir)
    {
        foreach (var file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && type == ECoreType.Xray)
                continue;

            var targetName = name;
            if (type == ECoreType.mihomo && name.StartsWith("mihomo", StringComparison.OrdinalIgnoreCase))
            {
                targetName = Utils.GetExeName("mihomo");
            }

            var destination = Path.Combine(destDir, targetName);
            File.Copy(file, destination, overwrite: true);
            if (!OperatingSystem.IsWindows() &&
                !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                File.SetUnixFileMode(destination,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
        }
    }

    private static string? GetPlatformUrlTemplate(CoreInfo coreInfo)
    {
        var arch = RuntimeInformation.ProcessArchitecture;
        if (Utils.IsWindows())
        {
            var url = arch switch
            {
                Architecture.Arm64 => coreInfo.DownloadUrlWinArm64,
                Architecture.X64 => coreInfo.DownloadUrlWin64,
                Architecture.X86 => coreInfo.DownloadUrlWin32,
                _ => null,
            };
            if (coreInfo.CoreType == ECoreType.sing_box && Environment.OSVersion.Version.Major < 10 &&
                arch == Architecture.X64 && url is not null)
            {
                url = url.Replace("-windows-amd64.zip", "-windows-amd64-legacy-windows-7.zip", StringComparison.Ordinal);
            }
            return url;
        }
        if (Utils.IsLinux())
        {
            return arch switch
            {
                Architecture.Arm64 => coreInfo.DownloadUrlLinuxArm64,
                Architecture.RiscV64 => coreInfo.DownloadUrlLinuxRiscV64,
                Architecture.LoongArch64 => coreInfo.DownloadUrlLinuxLoong64,
                Architecture.X64 => coreInfo.DownloadUrlLinux64,
                _ => null,
            };
        }
        if (Utils.IsMacOS())
        {
            return arch switch
            {
                Architecture.Arm64 => coreInfo.DownloadUrlOSXArm64,
                Architecture.X64 => coreInfo.DownloadUrlOSX64,
                _ => null,
            };
        }
        return null;
    }

    private sealed record GitHubAssetMetadata(string Name, string DownloadUrl, string? Sha256, long Size);
    private sealed record GitHubReleaseMetadata(string TagName, string? Body, bool Draft, bool Prerelease, List<GitHubAssetMetadata> Assets);

    private static async Task<GitHubReleaseMetadata?> FetchGitHubReleaseAsync(HttpClient http, string? releaseApiUrl, bool includePrerelease, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(releaseApiUrl))
            return null;

        var url = includePrerelease || !releaseApiUrl.EndsWith("/releases", StringComparison.Ordinal)
            ? releaseApiUrl
            : $"{releaseApiUrl}/latest";
        var json = await http.GetStringAsync(url, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        JsonElement chosen = default;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                    continue;
                if (!includePrerelease && element.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
                    continue;
                chosen = element;
                break;
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            chosen = doc.RootElement;
        }

        if (chosen.ValueKind != JsonValueKind.Object)
            return null;

        var tag = chosen.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
        var body = chosen.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() : null;
        var isDraft = chosen.TryGetProperty("draft", out var dProp) && dProp.GetBoolean();
        var isPre = chosen.TryGetProperty("prerelease", out var pProp) && pProp.GetBoolean();
        var assets = new List<GitHubAssetMetadata>();

        if (chosen.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsProp.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? "" : "";
                var dl = asset.TryGetProperty("browser_download_url", out var uProp) ? uProp.GetString() ?? "" : "";
                var size = asset.TryGetProperty("size", out var sProp) && sProp.TryGetInt64(out var parsedSize) ? parsedSize : 0;
                var digest = asset.TryGetProperty("digest", out var digProp) ? digProp.GetString() : null;
                string? sha256 = null;
                if (!string.IsNullOrWhiteSpace(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71)
                    sha256 = digest[7..];
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(dl))
                    assets.Add(new(name, dl, sha256, size));
            }
        }

        return new GitHubReleaseMetadata(tag, body, isDraft, isPre, assets);
    }

    private static HttpClient CreateHttpClient(Config config)
    {
        IWebProxy? proxy = null;
        try
        {
            if (CoreManager.Instance.IsRunning)
            {
                var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
                if (port > 0)
                    proxy = new WebProxy(Global.Loopback, port);
            }
        }
        catch (Exception)
        {
            proxy = null;
        }

        var handler = new HttpClientHandler
        {
            Proxy = proxy,
            UseProxy = proxy is not null,
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(6) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DicodePing", Utils.GetVersionInfo()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static string GetArchiveExtension(string url)
    {
        if (url.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
            return ".tar.gz";
        if (url.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            return ".gz";
        return ".zip";
    }

    private static string FormatMb(long bytes) => (bytes / (1024d * 1024d)).ToString("0.0");

    private static string? ReadVersionStamp(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("version", out var prop) ? prop.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteVersionStamp(string path, string version, string? sha256)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { version, sha256, updatedUtc = DateTime.UtcNow.ToString("O") });
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("CoreStore write version stamp failed", ex);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }
}

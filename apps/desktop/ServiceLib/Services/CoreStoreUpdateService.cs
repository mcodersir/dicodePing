using System.ComponentModel;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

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

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            await PopulateLocalAsync(item, updateService);
            if (!checkRemote)
            {
                item.LatestVersion = item.IsGeo
                    ? (item.LatestVersion ?? item.PinnedVersion)
                    : (NonZeroVersion(item.LatestVersion) ?? NonZeroVersion(item.PinnedVersion));
                item.State = EvaluateLocalState(item);
                continue;
            }

            try
            {
                await ExecuteWithProxyFallbackAsync(config, async http =>
                {
                    if (item.IsGeo)
                        await PopulateRemoteGeoAsync(item, http, ct).ConfigureAwait(false);
                    else if (item.CoreType is { } coreType)
                    {
                        var corePrerelease = CoreInfoManager.Instance.GetCheckPreRelease(coreType, includePrerelease);
                        await PopulateRemoteCoreAsync(item, coreType, corePrerelease, http, ct).ConfigureAwait(false);
                    }
                    return true;
                }, ct).ConfigureAwait(false);
                item.State = EvaluateRemoteState(item);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"CoreStore inspect failed ({item.Id})", ex);
                item.LatestVersion = item.IsGeo
                    ? (item.LatestVersion ?? item.PinnedVersion)
                    : (NonZeroVersion(item.LatestVersion) ?? NonZeroVersion(item.PinnedVersion));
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
        if (string.IsNullOrWhiteSpace(item.DownloadUrl) && item.GeoAssets.Count == 0)
        {
            await ExecuteWithProxyFallbackAsync(config, async http =>
            {
                if (item.IsGeo)
                    await PopulateRemoteGeoAsync(item, http, ct).ConfigureAwait(false);
                else if (item.CoreType is { } coreType)
                {
                    var corePrerelease = CoreInfoManager.Instance.GetCheckPreRelease(coreType, config.CheckUpdateItem.CheckPreReleaseUpdate);
                    await PopulateRemoteCoreAsync(item, coreType, corePrerelease, http, ct).ConfigureAwait(false);
                }
                return true;
            }, ct).ConfigureAwait(false);
        }

        if (item.IsGeo)
        {
            await ExecuteWithProxyFallbackAsync(config, async http =>
            {
                await InstallGeoAsync(item, http, progress, ct).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);
            return;
        }

        if (item.CoreType is not { } type || string.IsNullOrWhiteSpace(item.DownloadUrl))
            throw new InvalidOperationException("No compatible download URL is available for this platform.");

        var tempArchive = Utils.GetTempPath($"core-{item.Id}-{Guid.NewGuid():N}{GetArchiveExtension(item.DownloadUrl)}");
        var staging = Utils.GetTempPath($"core-stage-{item.Id}-{Guid.NewGuid():N}");
        try
        {
            await ExecuteWithProxyFallbackAsync(config, async http =>
            {
                await DownloadAndVerifyFileAsync(http, item.DownloadUrl, tempArchive, item.ExpectedSha256, item.ExpectedSize, progress, ct).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);
            progress?.Report(new(100, true, "Extracting and verifying runtime..."));

            Directory.CreateDirectory(staging);
            await ExtractArchiveSafelyAsync(tempArchive, staging, type, ct).ConfigureAwait(false);

            if (CoreManager.Instance.IsRunning)
                await CoreManager.Instance.CoreStop().ConfigureAwait(false);
            await EntryHopService.StopAsync().ConfigureAwait(false);

            var destDir = Utils.GetBinPath("", type.ToString());
            Directory.CreateDirectory(destDir);
            StopLockedCoreProcesses(type, destDir);
            CopyExtractedRuntime(type, staging, destDir);

            if (!string.IsNullOrWhiteSpace(item.LatestVersion))
                WriteVersionStamp(Path.Combine(destDir, "runtime-versions.json"), item.LatestVersion, item.ExpectedSha256);

            item.InstalledVersion = NonZeroVersion(item.LatestVersion) ?? item.LatestVersion ?? NonZeroVersion(item.PinnedVersion);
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

        return await ExecuteWithProxyFallbackAsync(config, async http =>
        {
            var release = await FetchGitHubReleaseAsync(http, core.ReleaseApiUrl, includePrerelease, ct).ConfigureAwait(false);
            if (release is null)
            {
                return new AppReleaseStepInfo(current, null, false, string.Empty, platformName, null, null, 0);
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
                var asset = MatchReleaseAsset(ECoreType.v2rayN, release.Assets, assetName);
                if (asset is not null)
                {
                    downloadUrl = asset.DownloadUrl;
                    sha256 = asset.Sha256 ?? await ResolveSiblingSha256Async(http, release.Assets, asset.Name, ct).ConfigureAwait(false);
                    size = asset.Size;
                    platformName = asset.Name;
                }
                else if (release.Assets.Count == 0)
                {
                    downloadUrl = expectedUrl;
                    platformName = assetName;
                }
            }

            return new AppReleaseStepInfo(
                current,
                versionText,
                hasUpdate,
                release.Body?.Trim() ?? string.Empty,
                platformName,
                downloadUrl,
                sha256,
                size);
        }, ct).ConfigureAwait(false);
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
        await ExecuteWithProxyFallbackAsync(config, async http =>
        {
            await DownloadAndVerifyFileAsync(http, release.DownloadUrl, destinationPath, release.ExpectedSha256, release.ExpectedSize, progress, ct).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);

        if (destinationPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(destinationPath);
            if (archive.Entries.All(e => e.Length <= 0))
                throw new InvalidDataException("Downloaded update package is empty.");
        }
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
        item.InstalledVersion = !IsZeroVersion(version)
            ? version.ToStandardVersionString()
            : NonZeroVersion(item.PinnedVersion);
    }

    private static async Task PopulateRemoteCoreAsync(CoreStoreItemStatus item, ECoreType type, bool preRelease, HttpClient http, CancellationToken ct)
    {
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        if (coreInfo is null)
            return;

        var template = GetPlatformUrlTemplate(coreInfo);
        if (string.IsNullOrWhiteSpace(template) || string.IsNullOrWhiteSpace(coreInfo.ReleaseApiUrl))
        {
            item.LatestVersion = NonZeroVersion(item.PinnedVersion) ?? NonZeroVersion(item.InstalledVersion);
            return;
        }

        var release = await FetchGitHubReleaseAsync(http, coreInfo.ReleaseApiUrl, preRelease, ct).ConfigureAwait(false);
        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
        {
            item.LatestVersion = NonZeroVersion(item.PinnedVersion) ?? NonZeroVersion(item.InstalledVersion);
            return;
        }

        var rawTag = release.TagName.Trim();
        var plainVer = rawTag.TrimStart('v', 'V');
        var semVer = new SemanticVersion(rawTag);
        if ((IsZeroVersion(semVer) && release.Assets.Count == 0) || string.IsNullOrWhiteSpace(plainVer) || plainVer == "0.0.0")
        {
            item.LatestVersion = NonZeroVersion(item.PinnedVersion) ?? NonZeroVersion(item.InstalledVersion);
            return;
        }

        var tagWithV = rawTag.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? "v" + rawTag[1..]
            : "v" + plainVer;
        var formattedUrl = type is ECoreType.sing_box or ECoreType.usque
            ? string.Format(template, tagWithV, plainVer)
            : string.Format(template, tagWithV);
        var assetName = Path.GetFileName(formattedUrl);
        var asset = MatchReleaseAsset(type, release.Assets, assetName);

        item.LatestVersion = !IsZeroVersion(semVer)
            ? plainVer
            : (NonZeroVersion(item.PinnedVersion) ?? plainVer);
        item.DownloadUrl = asset?.DownloadUrl ?? (release.Assets.Count == 0 ? formattedUrl : null);
        item.ExpectedSha256 = asset is not null
            ? (asset.Sha256 ?? await ResolveSiblingSha256Async(http, release.Assets, asset.Name, ct).ConfigureAwait(false))
            : null;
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
        if (IsZeroVersion(latest) || IsZeroVersion(installed))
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
                IProgress<CoreStoreProgress>? stepProgress = progress is null
                    ? null
                    : new InlineProgress<CoreStoreProgress>(p =>
                        progress.Report(new(stepBase + p.Percent * 0.5, p.Verifying, $"{asset.FileName} · {p.Detail}")));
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

        if (downloaded <= 0)
            throw new InvalidDataException("Downloaded payload is empty.");

        var digest = Convert.ToHexString(sha.GetHashAndReset());
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            progress?.Report(new(100, true, "SHA-256 verification..."));
            if (!digest.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 checksum verification failed.");
        }
        else
        {
            progress?.Report(new(100, true, "Verifying archive integrity..."));
        }
    }

    private static async Task ExtractArchiveSafelyAsync(string archivePath, string stagingDir, ECoreType? coreType, CancellationToken ct)
    {
        var root = Path.GetFullPath(stagingDir);
        if (!Path.EndsInDirectorySeparator(root))
            root += Path.DirectorySeparatorChar;

        var lower = archivePath.ToLowerInvariant();
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal))
        {
            await using var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var gz = new GZipStream(fs, CompressionMode.Decompress);
            await using var reader = new TarReader(gz);
            var entryCount = 0;
            while (await reader.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                if (++entryCount > 4096)
                    throw new InvalidDataException("Too many entries in archive.");
                if (entry.EntryType is TarEntryType.Directory or TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes)
                    continue;
                if (string.IsNullOrWhiteSpace(entry.Name))
                    continue;
                var target = Path.GetFullPath(Path.Combine(root, entry.Name));
                if (!target.StartsWith(root, StringComparison.Ordinal))
                    throw new InvalidDataException("Archive entry escapes staging directory.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (entry.DataStream is not null)
                {
                    await using var dest = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
                    await entry.DataStream.CopyToAsync(dest, ct).ConfigureAwait(false);
                }
            }
        }
        else if (lower.EndsWith(".gz", StringComparison.Ordinal))
        {
            var exeName = coreType == ECoreType.mihomo
                ? Utils.GetExeName("mihomo")
                : Utils.GetExeName(CoreInfoManager.Instance.GetCoreInfo(coreType ?? ECoreType.mihomo)?.CoreExes?.FirstOrDefault() ?? "core");
            var target = Path.Combine(root, exeName);
            Directory.CreateDirectory(root);
            await using var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var gz = new GZipStream(fs, CompressionMode.Decompress);
            await using var dest = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            await gz.CopyToAsync(dest, ct).ConfigureAwait(false);
        }
        else
        {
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

        VerifyExtractedExecutable(stagingDir, coreType);
    }

    private static void VerifyExtractedExecutable(string stagingDir, ECoreType? coreType)
    {
        var extractedFiles = Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories)
            .Select(p => new FileInfo(p))
            .Where(f => f.Length > 0)
            .ToList();
        if (extractedFiles.Count == 0)
            throw new InvalidDataException("Extracted archive contains no non-empty files.");

        if (coreType is not { } type)
            return;

        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        var expectedExes = coreInfo?.CoreExes;
        if (expectedExes is null || expectedExes.Count == 0)
            return;

        var hasExecutable = extractedFiles.Any(file =>
        {
            var name = file.Name;
            if (type == ECoreType.mihomo && (name.StartsWith("mihomo", StringComparison.OrdinalIgnoreCase) || name.StartsWith("clash", StringComparison.OrdinalIgnoreCase)))
                return true;
            return expectedExes.Any(exe =>
                string.Equals(name, Utils.GetExeName(exe), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileNameWithoutExtension(name), exe, StringComparison.OrdinalIgnoreCase));
        });

        if (!hasExecutable)
            throw new InvalidDataException($"Extracted archive for {type} does not contain an expected executable.");
    }

    private static void StopLockedCoreProcesses(ECoreType type, string destDir)
    {
        try
        {
            var fullDest = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var binRoot = Path.GetFullPath(Utils.GetBinPath("")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var targetProcessNames = GetCoreProcessNames(type);

            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id == Environment.ProcessId)
                        continue;

                    string? exePath = null;
                    try
                    {
                        exePath = proc.MainModule?.FileName;
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
                    {
                        exePath = null;
                    }

                    var matched = false;
                    var matchedLabel = proc.ProcessName;
                    if (!string.IsNullOrWhiteSpace(exePath))
                    {
                        var fullExe = Path.GetFullPath(exePath);
                        var inTargetDir = fullExe.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase);
                        var isHelperInBin = fullExe.StartsWith(binRoot, StringComparison.OrdinalIgnoreCase) &&
                            targetProcessNames.Contains(Path.GetFileNameWithoutExtension(fullExe));
                        matched = inTargetDir || isHelperInBin;
                        matchedLabel = fullExe;
                    }
                    else
                    {
                        matched = targetProcessNames.Contains(proc.ProcessName);
                    }

                    if (!matched)
                        continue;

                    Logging.SaveLog($"CoreStore stopping locked process before install: {matchedLabel} (pid={proc.Id})");
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
                catch (Exception ex)
                {
                    Logging.SaveLog($"CoreStore process cleanup warning ({type})", ex);
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"CoreStore StopLockedCoreProcesses failed ({type})", ex);
        }
    }

    private static HashSet<string> GetCoreProcessNames(ECoreType type)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        foreach (var exe in coreInfo?.CoreExes ?? [])
            names.Add(Path.GetFileNameWithoutExtension(exe));

        switch (type)
        {
            case ECoreType.Xray:
                names.Add("xray");
                names.Add("p-xray-p");
                break;
            case ECoreType.sing_box:
                names.Add("sing-box");
                names.Add("sing-box-client");
                break;
            case ECoreType.mihomo:
                names.Add("mihomo");
                names.Add("clash");
                break;
            case ECoreType.aether:
                names.Add("aether");
                names.Add("psiphon-tunnel-core");
                names.Add("lyrebird");
                names.Add("dicode-fox");
                names.Add("dicode-fox-owned-provider");
                break;
            case ECoreType.usque:
                names.Add("usque");
                names.Add("dicode-fox");
                names.Add("dicode-fox-owned-provider");
                break;
        }
        return names;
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
            var tempDest = Path.Combine(destDir, $".{targetName}.{Guid.NewGuid():N}.tmp");
            var backupDest = Path.Combine(destDir, $".{targetName}.{Guid.NewGuid():N}.bak");

            try
            {
                File.Copy(file, tempDest, overwrite: true);
                if (!OperatingSystem.IsWindows() &&
                    !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    File.SetUnixFileMode(tempDest,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }

                ReplaceFileAtomicallyWithRetry(tempDest, destination, backupDest);
            }
            finally
            {
                TryDeleteFile(tempDest);
                if (File.Exists(destination))
                    TryDeleteFile(backupDest);
            }
        }
    }

    private static void ReplaceFileAtomicallyWithRetry(string tempSource, string destination, string backupDest)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!File.Exists(destination))
                {
                    File.Move(tempSource, destination, overwrite: true);
                    return;
                }

                File.Move(destination, backupDest, overwrite: true);
                try
                {
                    File.Move(tempSource, destination, overwrite: true);
                    TryDeleteFile(backupDest);
                    return;
                }
                catch
                {
                    if (!File.Exists(destination) && File.Exists(backupDest))
                        File.Move(backupDest, destination, overwrite: true);
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 3)
            {
                Thread.Sleep(250 * (attempt + 1));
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

    internal sealed record GitHubAssetMetadata(string Name, string DownloadUrl, string? Sha256, long Size);
    private sealed record GitHubReleaseMetadata(string TagName, string? Body, bool Draft, bool Prerelease, List<GitHubAssetMetadata> Assets);

    private static async Task<GitHubReleaseMetadata?> FetchGitHubReleaseAsync(HttpClient http, string? releaseApiUrl, bool includePrerelease, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(releaseApiUrl))
            return null;

        var trimmedApi = releaseApiUrl.TrimEnd('/');
        var isReleasesRoot = trimmedApi.EndsWith("/releases", StringComparison.Ordinal);
        string? json = null;
        var latestMissing = false;

        if (!includePrerelease && isReleasesRoot)
        {
            using var latestResponse = await http.GetAsync($"{trimmedApi}/latest", ct).ConfigureAwait(false);
            if (latestResponse.IsSuccessStatusCode)
            {
                var candidate = await latestResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(candidate))
                    json = candidate;
            }
            if (json is null)
                latestMissing = true;
        }

        if (json is null)
        {
            var listUrl = isReleasesRoot ? $"{trimmedApi}?per_page=10" : trimmedApi;
            json = await http.GetStringAsync(listUrl, ct).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(json))
            return null;

        using var doc = JsonDocument.Parse(json);

        JsonElement chosen = default;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            chosen = SelectReleaseFromList(doc.RootElement, includePrerelease, allowPrereleaseFallback: latestMissing);
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            chosen = doc.RootElement;
            if (chosen.TryGetProperty("draft", out var d) && d.GetBoolean() && isReleasesRoot)
            {
                var listJson = await http.GetStringAsync($"{trimmedApi}?per_page=10", ct).ConfigureAwait(false);
                using var listDoc = JsonDocument.Parse(listJson);
                if (listDoc.RootElement.ValueKind == JsonValueKind.Array)
                    return ParseReleaseObject(SelectReleaseFromList(listDoc.RootElement, includePrerelease, allowPrereleaseFallback: true));
            }
        }

        return ParseReleaseObject(chosen);
    }

    private static JsonElement SelectReleaseFromList(JsonElement array, bool includePrerelease, bool allowPrereleaseFallback)
    {
        JsonElement chosen = default;
        JsonElement fallback = default;
        JsonElement prereleaseFallback = default;

        foreach (var element in array.EnumerateArray())
        {
            if (element.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                continue;
            var candidateTag = element.TryGetProperty("tag_name", out var tProp) ? tProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(candidateTag))
                continue;

            var isPre = element.TryGetProperty("prerelease", out var pre) && pre.GetBoolean();
            if (isPre && !includePrerelease)
            {
                if (allowPrereleaseFallback && prereleaseFallback.ValueKind == JsonValueKind.Undefined)
                    prereleaseFallback = element;
                continue;
            }

            if (fallback.ValueKind == JsonValueKind.Undefined)
                fallback = element;
            if (!IsZeroVersion(new SemanticVersion(candidateTag.Trim())))
            {
                chosen = element;
                break;
            }
        }

        if (chosen.ValueKind == JsonValueKind.Object)
            return chosen;
        if (fallback.ValueKind == JsonValueKind.Object)
            return fallback;
        return prereleaseFallback;
    }

    private static GitHubReleaseMetadata? ParseReleaseObject(JsonElement chosen)
    {
        if (chosen.ValueKind != JsonValueKind.Object)
            return null;

        var tag = chosen.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(tag))
            return null;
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

    internal static GitHubAssetMetadata? MatchReleaseAsset(ECoreType type, IReadOnlyList<GitHubAssetMetadata> assets, string? expectedAssetName)
    {
        if (assets.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(expectedAssetName))
        {
            var exact = assets.FirstOrDefault(a => string.Equals(a.Name, expectedAssetName, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact;
        }

        var arch = RuntimeInformation.ProcessArchitecture;
        var osTokens = Utils.IsWindows() ? new[] { "windows", "win" }
            : Utils.IsLinux() ? new[] { "linux" }
            : Utils.IsMacOS() ? new[] { "darwin", "macos", "osx" }
            : [];
        if (osTokens.Length == 0)
            return null;

        var archTokens = arch switch
        {
            Architecture.X64 => new[] { "amd64", "x86_64", "x64", "64" },
            Architecture.Arm64 => new[] { "arm64", "aarch64" },
            Architecture.X86 => new[] { "386", "x86", "32" },
            Architecture.RiscV64 => new[] { "riscv64" },
            Architecture.LoongArch64 => new[] { "loong64", "loongarch64" },
            _ => [],
        };
        if (archTokens.Length == 0)
            return null;

        var isLegacyWin = Utils.IsWindows() && Environment.OSVersion.Version.Major < 10;
        var candidates = assets
            .Where(a => IsArchiveAssetName(a.Name))
            .Where(a => ContainsPlatformToken(a.Name, osTokens))
            .Where(a => MatchesArchitectureTokens(a.Name, arch, archTokens))
            .OrderByDescending(a => ScoreAssetCandidate(type, a.Name, isLegacyWin))
            .ToList();

        return candidates.FirstOrDefault();
    }

    private static bool IsArchiveAssetName(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.EndsWith(".sha256", StringComparison.Ordinal) ||
            lower.EndsWith(".sha256sum", StringComparison.Ordinal) ||
            lower.EndsWith(".dgst", StringComparison.Ordinal) ||
            lower.EndsWith(".sig", StringComparison.Ordinal) ||
            lower.EndsWith(".minisig", StringComparison.Ordinal) ||
            lower.EndsWith(".asc", StringComparison.Ordinal) ||
            lower.EndsWith(".txt", StringComparison.Ordinal) ||
            lower.EndsWith(".md", StringComparison.Ordinal) ||
            lower.Contains("checksum", StringComparison.Ordinal))
            return false;
        return lower.EndsWith(".zip", StringComparison.Ordinal) ||
               lower.EndsWith(".tar.gz", StringComparison.Ordinal) ||
               lower.EndsWith(".gz", StringComparison.Ordinal);
    }

    private static bool ContainsPlatformToken(string assetName, string[] osTokens)
    {
        var lower = assetName.ToLowerInvariant();
        return osTokens.Any(tok => Regex.IsMatch(lower, $@"(^|[-_.]){Regex.Escape(tok)}($|[-_.])"));
    }

    private static bool MatchesArchitectureTokens(string assetName, Architecture arch, string[] archTokens)
    {
        var lower = assetName.ToLowerInvariant();
        if (arch == Architecture.X86 && (lower.Contains("x86_64", StringComparison.Ordinal) || lower.Contains("x64", StringComparison.Ordinal) || lower.Contains("amd64", StringComparison.Ordinal) || lower.Contains("arm64", StringComparison.Ordinal)))
            return false;
        if (arch == Architecture.X64 && (lower.Contains("arm64", StringComparison.Ordinal) || lower.Contains("aarch64", StringComparison.Ordinal)))
            return false;
        return archTokens.Any(tok => Regex.IsMatch(lower, $@"(^|[-_.]){Regex.Escape(tok)}($|[-_.])") || (tok == "64" && (lower.Contains("-64.", StringComparison.Ordinal) || lower.Contains("_64.", StringComparison.Ordinal))));
    }

    private static int ScoreAssetCandidate(ECoreType type, string name, bool isLegacyWin)
    {
        var lower = name.ToLowerInvariant();
        var score = 0;
        if (lower.Contains("legacy-windows-7", StringComparison.Ordinal))
            score += isLegacyWin ? 50 : -50;
        if (lower.Contains("portable", StringComparison.Ordinal))
            score += 20;
        if (type == ECoreType.mihomo)
        {
            if (lower.Contains("-v1-", StringComparison.Ordinal)) score += 30;
            else if (lower.Contains("compatible", StringComparison.Ordinal)) score += 20;
            if (lower.Contains("go120", StringComparison.Ordinal) || lower.Contains("go122", StringComparison.Ordinal)) score -= 10;
        }
        if (lower.Contains("android", StringComparison.Ordinal) || lower.Contains("ios", StringComparison.Ordinal))
            score -= 100;
        return score;
    }

    private static async Task<string?> ResolveSiblingSha256Async(HttpClient http, IReadOnlyList<GitHubAssetMetadata> assets, string assetName, CancellationToken ct)
    {
        var checksumAsset = assets.FirstOrDefault(a =>
                string.Equals(a.Name, $"{assetName}.sha256", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Name, $"{assetName}.sha256sum", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Name, $"{assetName}.dgst", StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(a =>
                a.Name.Contains("checksum", StringComparison.OrdinalIgnoreCase) ||
                a.Name.Contains("sha256", StringComparison.OrdinalIgnoreCase));
        if (checksumAsset is null)
            return null;

        try
        {
            var text = await http.GetStringAsync(checksumAsset.DownloadUrl, ct).ConfigureAwait(false);
            return ParseSha256ForAsset(text, assetName);
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"CoreStore checksum fetch warning ({checksumAsset.Name})", ex);
            return null;
        }
    }

    internal static string? ParseSha256ForAsset(string content, string assetName)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            if (line.Contains(assetName, StringComparison.OrdinalIgnoreCase))
            {
                var match = Regex.Match(line, @"\b([a-fA-F0-9]{64})\b");
                if (match.Success)
                    return match.Groups[1].Value.ToLowerInvariant();
            }
        }

        // Xray .dgst format: SHA2-256= <hex>
        var dgst = Regex.Match(content, @"(?i)sha2?-?256\s*[=:]\s*([a-f0-9]{64})");
        if (dgst.Success)
            return dgst.Groups[1].Value.ToLowerInvariant();

        if (lines.Length == 1)
        {
            var single = Regex.Match(lines[0], @"\b([a-fA-F0-9]{64})\b");
            if (single.Success)
                return single.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    private static async Task<T> ExecuteWithProxyFallbackAsync<T>(Config config, Func<HttpClient, Task<T>> action, CancellationToken ct)
    {
        var socksProxy = TryGetLocalProxy(config);
        var preferProxy = socksProxy is not null && CoreManager.Instance.IsRunning;

        using var primaryClient = CreateHttpClient(preferProxy ? socksProxy : null);
        try
        {
            return await action(primaryClient).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && socksProxy is not null &&
                                   ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Logging.SaveLog($"CoreStore primary transport failed ({(preferProxy ? "proxy" : "direct")}), trying fallback", ex);
            using var fallbackClient = CreateHttpClient(preferProxy ? null : socksProxy);
            return await action(fallbackClient).ConfigureAwait(false);
        }
    }

    private static IWebProxy? TryGetLocalProxy(Config config)
    {
        try
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            if (port > 0)
                return new WebProxy(Global.Loopback, port);
        }
        catch
        {
        }
        return null;
    }

    private static HttpClient CreateHttpClient(IWebProxy? proxy)
    {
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

    public static void RecordGeoVersionStamp(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return;
        if (File.Exists(Utils.GetBinPath("geoip.dat")) && File.Exists(Utils.GetBinPath("geosite.dat")))
            WriteVersionStamp(Utils.GetBinPath("geo-versions.json"), version, null);
    }

    private static bool IsZeroVersion(SemanticVersion version) =>
        string.Equals(version.ToVersionString(), "0.0.0", StringComparison.Ordinal);

    private static string? NonZeroVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return null;
        var parsed = new SemanticVersion(version.Trim());
        return IsZeroVersion(parsed) ? null : parsed.ToStandardVersionString();
    }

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

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}

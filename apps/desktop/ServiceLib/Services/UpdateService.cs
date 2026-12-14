namespace ServiceLib.Services;

public class UpdateService(Config config, Func<bool, string, Task> updateFunc)
{
    private readonly Config? _config = config;
    private readonly Func<bool, string, Task>? _updateFunc = updateFunc;
    private readonly int _timeout = 30;
    private static readonly string _tag = "UpdateService";

    public async Task CheckUpdateGuiN(bool preRelease)
    {
        var url = string.Empty;
        var fileName = string.Empty;

        DownloadService downloadHandle = new();
        downloadHandle.UpdateCompleted += (sender2, args) =>
        {
            if (args.Success)
            {
                _ = UpdateFunc(false, ResUI.MsgDownloadV2rayCoreSuccessfully);
                _ = UpdateFunc(true, Utils.UrlEncode(fileName));
            }
            else
            {
                _ = UpdateFunc(false, args.Msg);
            }
        };
        downloadHandle.Error += (sender2, args) =>
        {
            _ = UpdateFunc(false, args.GetException().Message);
        };

        await UpdateFunc(false, string.Format(ResUI.MsgStartUpdating, Global.AppName));
        var result = await CheckUpdateAsync(downloadHandle, ECoreType.v2rayN, preRelease);
        if (result.Success)
        {
            await UpdateFunc(false, string.Format(ResUI.MsgParsingSuccessfully, Global.AppName));
            await UpdateFunc(false, result.Msg);

            url = result.Url.ToString();
            fileName = Utils.GetTempPath(Utils.GetGuid());
            await downloadHandle.DownloadFileAsync(url, fileName, true, 600);
        }
        else
        {
            await UpdateFunc(false, result.Msg);
        }
    }

    public async Task CheckUpdateCore(ECoreType type, bool preRelease)
    {
        var url = string.Empty;
        var fileName = string.Empty;

        DownloadService downloadHandle = new();
        downloadHandle.UpdateCompleted += (sender2, args) =>
        {
            if (args.Success)
            {
                _ = UpdateFunc(false, ResUI.MsgDownloadV2rayCoreSuccessfully);
                _ = UpdateFunc(false, ResUI.MsgUnpacking);

                try
                {
                    _ = UpdateFunc(true, fileName);
                }
                catch (Exception ex)
                {
                    _ = UpdateFunc(false, ex.Message);
                }
            }
            else
            {
                _ = UpdateFunc(false, args.Msg);
            }
        };
        downloadHandle.Error += (sender2, args) =>
        {
            _ = UpdateFunc(false, args.GetException().Message);
        };

        await UpdateFunc(false, string.Format(ResUI.MsgStartUpdating, type));
        var checkPreRelease = CoreInfoManager.Instance.GetCheckPreRelease(type, preRelease);
        var result = await CheckUpdateAsync(downloadHandle, type, checkPreRelease);
        if (result.Success)
        {
            await UpdateFunc(false, string.Format(ResUI.MsgParsingSuccessfully, type));
            await UpdateFunc(false, result.Msg);

            url = result.Url.ToString();
            var ext = url.Contains(".tar.gz") ? ".tar.gz" : Path.GetExtension(url);
            fileName = Utils.GetTempPath(Utils.GetGuid() + ext);
            await downloadHandle.DownloadFileAsync(url, fileName, true, _timeout);
        }
        else
        {
            if (!result.Msg.IsNullOrEmpty())
            {
                await UpdateFunc(false, result.Msg);
            }
        }
    }

    public async Task<UpdateResult> CheckHasUpdateOnly(ECoreType type, bool preRelease)
    {
        if (!CoreInfoManager.Instance.IsCheckUpdateSupported(type))
        {
            return new UpdateResult(false, ResUI.MsgNotSupport);
        }

        var downloadHandle = new DownloadService();
        var checkPreRelease = CoreInfoManager.Instance.GetCheckPreRelease(type, preRelease);
        return await CheckUpdateAsync(downloadHandle, type, checkPreRelease);
    }

    public async Task<List<string>> CheckHasUpdateOnlyAll(bool preRelease)
    {
        var msgs = new List<string>();
        foreach (var type in CoreInfoManager.Instance.GetCheckUpdateCoreTypes())
        {
            if (!(_config.CheckUpdateItem.SelectedCoreTypes?.Contains(type.ToString()) ?? true))
            {
                continue;
            }

            var result = await CheckHasUpdateOnly(type, preRelease);
            if (result.Success && result.Version != null)
            {
                var displayType = type == ECoreType.v2rayN ? Global.AppName : type.ToString();
                var msg = string.Format(ResUI.MsgCheckUpdateHasNewVersion, displayType, result.Version);
                msgs.Add(msg);
                AppManager.Instance.SetLastCheckUpdateResult(type, msg);
            }
            else
            {
                AppManager.Instance.SetLastCheckUpdateResult(type, result.Msg);
            }
        }
        return msgs;
    }

    public async Task UpdateGeoFileAll()
    {
        await UpdateGeoFiles();
        await UpdateOtherFiles();
        await UpdateSrsFileAll();
        await UpdateFunc(true, string.Format(ResUI.MsgDownloadGeoFileSuccessfully, "geo"));
    }

    #region CheckUpdate private

    private async Task<UpdateResult> CheckUpdateAsync(DownloadService downloadHandle, ECoreType type, bool preRelease)
    {
        try
        {
            var result = await GetRemoteVersion(downloadHandle, type, preRelease);
            if (!result.Success || result.Version is null)
            {
                return result;
            }
            return await ParseDownloadUrl(type, result);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(false, ex.Message);
            return new UpdateResult(false, ex.Message);
        }
    }

    private async Task<UpdateResult> GetRemoteVersion(DownloadService downloadHandle, ECoreType type, bool preRelease)
    {
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
        var tagName = string.Empty;
        string? matchedAssetUrl = null;
        var needApiFallback = preRelease;

        if (!preRelease && coreInfo?.Url is not null)
        {
            var url = $"{coreInfo.Url.TrimEnd('/')}/latest";
            var lastUrl = await downloadHandle.UrlRedirectAsync(url, true);
            if (lastUrl != null && lastUrl.Contains("/tag/", StringComparison.Ordinal))
            {
                tagName = lastUrl.Split("/tag/").LastOrDefault() ?? string.Empty;
            }
            else
            {
                needApiFallback = true;
            }
        }

        if (needApiFallback && !string.IsNullOrWhiteSpace(coreInfo?.ReleaseApiUrl))
        {
            var apiUrl = coreInfo.ReleaseApiUrl.TrimEnd('/');
            var listUrl = apiUrl.EndsWith("/releases", StringComparison.Ordinal) ? $"{apiUrl}?per_page=10" : apiUrl;
            var result = await downloadHandle.TryDownloadString(listUrl, true, Global.AppName);
            if (result.IsNullOrEmpty())
            {
                result = await downloadHandle.TryDownloadString(listUrl, false, Global.AppName);
            }
            if (!result.IsNullOrEmpty())
            {
                var gitHubReleases = JsonUtils.Deserialize<List<GitHubRelease>>(result);
                var gitHubRelease = gitHubReleases?
                    .Where(r => !r.Draft && (preRelease || !r.Prerelease))
                    .OrderByDescending(r => r.PublishedAt)
                    .FirstOrDefault()
                    ?? (!preRelease ? gitHubReleases?.Where(r => !r.Draft).OrderByDescending(r => r.PublishedAt).FirstOrDefault() : null);

                tagName = gitHubRelease?.TagName ?? string.Empty;
                if (gitHubRelease?.Assets is { Count: > 0 })
                {
                    var mapped = gitHubRelease.Assets
                        .Where(a => !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl))
                        .Select(a => new CoreStoreUpdateService.GitHubAssetMetadata(a.Name!, a.BrowserDownloadUrl!, null, a.Size))
                        .ToList();
                    matchedAssetUrl = CoreStoreUpdateService.MatchReleaseAsset(type, mapped, null)?.DownloadUrl;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(tagName))
            return new UpdateResult(false, "");
        var parsedTag = new SemanticVersion(tagName.Trim());
        if (string.Equals(parsedTag.ToVersionString(), "0.0.0", StringComparison.Ordinal))
            return new UpdateResult(false, "");
        return new UpdateResult(true, parsedTag) { Url = matchedAssetUrl };
    }

    public async Task<SemanticVersion> GetCoreVersion(ECoreType type)
    {
        try
        {
            var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
            var filePath = string.Empty;
            foreach (var name in coreInfo.CoreExes ?? [])
            {
                var vName = Utils.GetBinPath(Utils.GetExeName(name), coreInfo.CoreType.ToString());
                if (File.Exists(vName))
                {
                    filePath = vName;
                    break;
                }
            }

            if (!File.Exists(filePath))
            {
                return new SemanticVersion("");
            }

            var result = await Utils.GetCliWrapOutput(filePath, coreInfo.VersionArg);
            var echo = result ?? "";
            var parsed = CoreRuntimeVersion.Parse(type, echo);
            if (!string.Equals(parsed.ToVersionString(), "0.0.0", StringComparison.Ordinal))
            {
                return parsed;
            }
            var stored = ReadStoredRuntimeVersion(type);
            if (!string.Equals(stored.ToVersionString(), "0.0.0", StringComparison.Ordinal))
            {
                return stored;
            }
            return coreInfo?.PinnedVersion is { } pinned ? new SemanticVersion(pinned) : parsed;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(false, ex.Message);
            return new SemanticVersion("");
        }
    }

    public static SemanticVersion ReadStoredRuntimeVersion(ECoreType type)
    {
        try
        {
            var versionFile = Utils.GetBinPath("runtime-versions.json", type.ToString());
            if (!File.Exists(versionFile))
                return new SemanticVersion("");
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(versionFile));
            if (doc.RootElement.TryGetProperty("version", out var prop) && prop.GetString() is { } text &&
                !string.IsNullOrWhiteSpace(text))
            {
                return new SemanticVersion(text);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
        return new SemanticVersion("");
    }

    private async Task<UpdateResult> ParseDownloadUrl(ECoreType type, UpdateResult result)
    {
        try
        {
            var version = result.Version ?? new SemanticVersion(0, 0, 0);
            if (string.Equals(version.ToVersionString(), "0.0.0", StringComparison.Ordinal))
            {
                return new UpdateResult(false, string.Empty);
            }

            var coreInfo = CoreInfoManager.Instance.GetCoreInfo(type);
            var coreUrl = await GetUrlFromCore(coreInfo) ?? string.Empty;
            SemanticVersion curVersion;
            string message;
            string? url;
            var rawTag = version.ToString().Trim();
            var plainVer = !string.IsNullOrWhiteSpace(rawTag) && !string.Equals(rawTag, "0.0.0", StringComparison.Ordinal)
                ? rawTag.TrimStart('v', 'V')
                : version.ToStandardVersionString();
            var tagWithV = rawTag.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? "v" + rawTag[1..]
                : "v" + plainVer;

            static string DisplayVersion(SemanticVersion ver, string? pinned, bool withV)
            {
                if (!string.Equals(ver.ToVersionString(), "0.0.0", StringComparison.Ordinal))
                    return ver.ToStandardVersionString(withV ? "v" : null);
                if (!string.IsNullOrWhiteSpace(pinned))
                    return withV && !pinned.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? $"v{pinned}" : pinned;
                return "—";
            }

            switch (type)
            {
                case ECoreType.v2fly:
                case ECoreType.Xray:
                case ECoreType.v2fly_v5:
                    {
                        curVersion = await GetCoreVersion(type);
                        message = string.Format(ResUI.IsLatestCore, type, DisplayVersion(curVersion, coreInfo?.PinnedVersion, withV: true));
                        url = result.Url?.ToString() ?? string.Format(coreUrl, tagWithV);
                        break;
                    }
                case ECoreType.mihomo:
                    {
                        curVersion = await GetCoreVersion(type);
                        message = string.Format(ResUI.IsLatestCore, type, DisplayVersion(curVersion, coreInfo?.PinnedVersion, withV: false));
                        url = result.Url?.ToString() ?? string.Format(coreUrl, tagWithV);
                        break;
                    }
                case ECoreType.sing_box:
                    {
                        curVersion = await GetCoreVersion(type);
                        message = string.Format(ResUI.IsLatestCore, type, DisplayVersion(curVersion, coreInfo?.PinnedVersion, withV: true));
                        url = result.Url?.ToString() ?? string.Format(coreUrl, tagWithV, plainVer);
                        break;
                    }
                case ECoreType.usque:
                    {
                        curVersion = await GetCoreVersion(type);
                        message = string.Format(ResUI.IsLatestCore, type, DisplayVersion(curVersion, coreInfo?.PinnedVersion, withV: true));
                        url = result.Url?.ToString() ?? string.Format(coreUrl, tagWithV, plainVer);
                        break;
                    }
                case ECoreType.aether:
                    {
                        curVersion = await GetCoreVersion(type);
                        message = string.Format(ResUI.IsLatestCore, type, DisplayVersion(curVersion, coreInfo?.PinnedVersion, withV: true));
                        url = result.Url?.ToString() ?? string.Format(coreUrl, tagWithV);
                        break;
                    }
                case ECoreType.v2rayN:
                    {
                        curVersion = new SemanticVersion(Utils.GetVersionInfo());
                        message = string.Format(ResUI.IsLatestN, Global.AppName, curVersion);
                        url = result.Url?.ToString() ?? string.Format(coreUrl, plainVer);
                        break;
                    }
                default:
                    throw new ArgumentException("Type");
            }

            if (type == ECoreType.v2rayN ? DicodeReleaseOrder.Compare(curVersion.ToString(), version.ToString()) >= 0 : curVersion >= version)
            {
                return new UpdateResult(false, message);
            }

            result.Url = url;
            return result;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(false, ex.Message);
            return new UpdateResult(false, ex.Message);
        }
    }

    private async Task<string?> GetUrlFromCore(CoreInfo? coreInfo)
    {
        if (Utils.IsWindows())
        {
            var arch = RuntimeInformation.ProcessArchitecture;
            var url = arch switch
            {
                Architecture.Arm64 => coreInfo?.DownloadUrlWinArm64,
                Architecture.X64 => coreInfo?.DownloadUrlWin64,
                Architecture.X86 => coreInfo?.DownloadUrlWin32,
                _ => null,
            };
            if (coreInfo?.CoreType == ECoreType.sing_box && Environment.OSVersion.Version.Major < 10 &&
                arch == Architecture.X64 && url is not null)
            {
                url = url.Replace("-windows-amd64.zip", "-windows-amd64-legacy-windows-7.zip", StringComparison.Ordinal);
            }

            if (coreInfo?.CoreType != ECoreType.v2rayN)
            {
                return url;
            }

            //Check for avalonia desktop windows version
            if (File.Exists(Path.Combine(Utils.GetBaseDirectory(), "libHarfBuzzSharp.dll")))
            {
                return coreInfo.CoreType == ECoreType.v2rayN ? url : url?.Replace(".zip", "-desktop.zip");
            }

            return url;
        }
        else if (Utils.IsLinux())
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => coreInfo?.DownloadUrlLinuxArm64,
                Architecture.RiscV64 => coreInfo?.DownloadUrlLinuxRiscV64,
                Architecture.LoongArch64 => coreInfo?.DownloadUrlLinuxLoong64,
                Architecture.X64 => coreInfo?.DownloadUrlLinux64,
                _ => null,
            };
        }
        else if (Utils.IsMacOS())
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => coreInfo?.DownloadUrlOSXArm64,
                Architecture.X64 => coreInfo?.DownloadUrlOSX64,
                _ => null,
            };
        }
        return await Task.FromResult("");
    }

    #endregion CheckUpdate private

    #region Geo private

    private async Task UpdateGeoFiles()
    {
        var geoUrl = string.IsNullOrEmpty(_config?.ConstItem.GeoSourceUrl)
            ? Global.GeoUrl
            : _config.ConstItem.GeoSourceUrl;

        List<string> files = ["geosite", "geoip"];
        foreach (var geoName in files)
        {
            var fileName = $"{geoName}.dat";
            var targetPath = Utils.GetBinPath($"{fileName}");
            var url = string.Format(geoUrl, geoName);

            await DownloadGeoFile(url, fileName, targetPath);
        }
    }

    private async Task UpdateOtherFiles()
    {
        //If it is not in China area, no update is required
        if (_config.ConstItem.GeoSourceUrl.IsNotEmpty())
        {
            return;
        }

        foreach (var url in Global.OtherGeoUrls)
        {
            var fileName = Path.GetFileName(url);
            var targetPath = Utils.GetBinPath($"{fileName}");

            await DownloadGeoFile(url, fileName, targetPath);
        }
    }

    private async Task UpdateSrsFileAll()
    {
        var geoipFiles = new List<string>();
        var geoSiteFiles = new List<string>();

        // Collect from routing rules
        var routingItems = await AppManager.Instance.RoutingItems();
        foreach (var routing in routingItems)
        {
            var rules = JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet);
            foreach (var item in rules ?? [])
            {
                AddPrefixedItems(item.Ip, Global.GeoIPPrefix, geoipFiles);
                AddPrefixedItems(item.Domain, Global.GeoSitePrefix, geoSiteFiles);
            }
        }

        // Collect from DNS configuration
        var dnsItem = await AppManager.Instance.GetDNSItem(ECoreType.sing_box);
        if (dnsItem != null)
        {
            ExtractDnsRuleSets(dnsItem.NormalDNS, geoipFiles, geoSiteFiles);
            ExtractDnsRuleSets(dnsItem.TunDNS, geoipFiles, geoSiteFiles);
        }

        // Append default items
        geoSiteFiles.AddRange(["google", "cn", "geolocation-cn", "category-ads-all"]);

        // Download files
        var path = Utils.GetBinPath("srss");
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        foreach (var item in geoipFiles.Distinct())
        {
            await UpdateSrsFile("geoip", item);
        }

        foreach (var item in geoSiteFiles.Distinct())
        {
            await UpdateSrsFile("geosite", item);
        }
    }

    private void AddPrefixedItems(List<string>? items, string prefix, List<string> output)
    {
        if (items == null)
        {
            return;
        }

        foreach (var item in items)
        {
            if (item.StartsWith(prefix))
            {
                output.Add(item.Substring(prefix.Length));
            }
        }
    }

    private void ExtractDnsRuleSets(string? dnsJson, List<string> geoipFiles, List<string> geoSiteFiles)
    {
        if (string.IsNullOrEmpty(dnsJson))
        {
            return;
        }

        try
        {
            var dns = JsonUtils.Deserialize<Dns4Sbox>(dnsJson);
            if (dns?.rules != null)
            {
                foreach (var rule in dns.rules)
                {
                    ExtractSrsRuleSets(rule, geoipFiles, geoSiteFiles);
                }
            }
        }
        catch { }
    }

    private void ExtractSrsRuleSets(Rule4Sbox? rule, List<string> geoipFiles, List<string> geoSiteFiles)
    {
        if (rule == null)
        {
            return;
        }

        AddPrefixedItems(rule.rule_set, "geosite-", geoSiteFiles);
        AddPrefixedItems(rule.rule_set, "geoip-", geoipFiles);

        // Handle nested rules recursively
        if (rule.rules != null)
        {
            foreach (var nestedRule in rule.rules)
            {
                ExtractSrsRuleSets(nestedRule, geoipFiles, geoSiteFiles);
            }
        }
    }

    internal static string? ResolveSafeSrsTargetPath(string type, string srsName)
    {
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(srsName))
            return null;

        if (srsName.Contains('/') || srsName.Contains('\\') || srsName.Contains("..", StringComparison.Ordinal) ||
            type.Contains('/') || type.Contains('\\') || type.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var fileName = $"{type}-{srsName}.srs";
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;

        var rootDir = Path.GetFullPath(Utils.GetBinPath("srss"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootPrefix = rootDir + Path.DirectorySeparatorChar;
        var targetPath = Path.GetFullPath(Path.Combine(rootDir, fileName));
        var comparison = Utils.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return targetPath.StartsWith(rootPrefix, comparison) ? targetPath : null;
    }

    private async Task UpdateSrsFile(string type, string srsName)
    {
        var targetPath = ResolveSafeSrsTargetPath(type, srsName);
        if (targetPath is null)
        {
            Logging.SaveLog($"Rejected unsafe rule-set name: {type}/{srsName}");
            return;
        }

        var srsUrl = string.IsNullOrEmpty(_config.ConstItem.SrsSourceUrl)
                        ? Global.SingboxRulesetUrl
                        : _config.ConstItem.SrsSourceUrl;

        var fileName = Path.GetFileName(targetPath);
        var url = string.Format(srsUrl, type, $"{type}-{srsName}", srsName);

        await DownloadGeoFile(url, fileName, targetPath);
    }

    private async Task DownloadGeoFile(string url, string fileName, string targetPath)
    {
        var tmpFileName = Utils.GetTempPath(Utils.GetGuid());

        DownloadService downloadHandle = new();
        downloadHandle.UpdateCompleted += (sender2, args) =>
        {
            if (args.Success)
            {
                _ = UpdateFunc(false, string.Format(ResUI.MsgDownloadGeoFileSuccessfully, fileName));

                try
                {
                    if (File.Exists(tmpFileName))
                    {
                        File.Copy(tmpFileName, targetPath, true);

                        File.Delete(tmpFileName);
                        //await    UpdateFunc(true, "");
                    }
                }
                catch (Exception ex)
                {
                    _ = UpdateFunc(false, ex.Message);
                }
            }
            else
            {
                _ = UpdateFunc(false, args.Msg);
            }
        };
        downloadHandle.Error += (sender2, args) =>
        {
            _ = UpdateFunc(false, args.GetException().Message);
        };

        await downloadHandle.DownloadFileAsync(url, tmpFileName, true, _timeout);
    }

    #endregion Geo private

    private async Task UpdateFunc(bool notify, string msg)
    {
        await (_updateFunc?.Invoke(notify, msg) ?? Task.CompletedTask);
    }
}

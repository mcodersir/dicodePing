namespace ServiceLib.Manager;

public sealed class CoreInfoManager
{
    private static readonly Lazy<CoreInfoManager> _instance = new(() => new());
    private List<CoreInfo>? _coreInfo;
    public static CoreInfoManager Instance => _instance.Value;

    public CoreInfoManager()
    {
        InitCoreInfo();
    }

    public CoreInfo? GetCoreInfo(ECoreType coreType)
    {
        if (_coreInfo == null)
        {
            InitCoreInfo();
        }
        return _coreInfo?.FirstOrDefault(t => t.CoreType == coreType);
    }

    public List<CoreInfo> GetCoreInfo()
    {
        if (_coreInfo == null)
        {
            InitCoreInfo();
        }
        return _coreInfo ?? [];
    }

    public string GetCoreExecFile(CoreInfo? coreInfo, out string msg)
    {
        var fileName = string.Empty;
        msg = string.Empty;
        if (coreInfo?.CoreType == ECoreType.sing_box && Utils.IsLegacyWindows())
        {
            foreach (var name in coreInfo.CoreExes ?? [])
            {
                var legacyName = Utils.GetBinPath(Path.Combine("legacy", Utils.GetExeName(name)), coreInfo.CoreType.ToString());
                if (File.Exists(legacyName))
                {
                    fileName = legacyName;
                    break;
                }
            }
        }
        if (fileName.IsNullOrEmpty())
        {
            foreach (var name in coreInfo?.CoreExes)
            {
                var vName = Utils.GetBinPath(Utils.GetExeName(name), coreInfo.CoreType.ToString());
                if (File.Exists(vName))
                {
                    fileName = vName;
                    break;
                }
            }
        }
        if (fileName.IsNullOrEmpty())
        {
            msg = string.Format(ResUI.NotFoundCore, Utils.GetBinPath("", coreInfo?.CoreType.ToString()), coreInfo?.CoreExes?.LastOrDefault(), coreInfo?.Url);
            Logging.SaveLog(msg);
        }
        else if (coreInfo.CoreType == ECoreType.Xray && Utils.IsWindows())
        {
            fileName = GetXrayAliasExecFile(fileName);
        }
        return fileName;
    }

    private static readonly object AliasLock = new();
    private static readonly Dictionary<string, string> VerifiedAliases = new();
    private const string XrayAliasExeName = "p-xray-p.exe";

    // Windows treats a process named "xray.exe" as suspicious (XTLS/Xray-core#4427), so the core is run from a
    // copy under another name; xray.exe itself is kept (and stays the update target) for third-party tools.
    private static string GetXrayAliasExecFile(string xrayExe)
    {
        lock (AliasLock)
        {
            var aliasExe = Path.Combine(Path.GetDirectoryName(xrayExe) ?? string.Empty, XrayAliasExeName);
            string Stamp(string path) { var f = new FileInfo(path); return $"{f.Length}|{f.LastWriteTimeUtc.Ticks}"; }
            var temporary = aliasExe + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                NativeLaunchPolicy.Validate(xrayExe);
                var stamp = Stamp(xrayExe) + "|" + (File.Exists(aliasExe) ? Stamp(aliasExe) : "missing");
                if (VerifiedAliases.GetValueOrDefault(xrayExe) == stamp) return aliasExe;
                if (!File.Exists(aliasExe) || !IsSameFileContent(xrayExe, aliasExe)) {
                    File.Copy(xrayExe, temporary, true);
                    NativeLaunchPolicy.ReadWindowsMachine(temporary);
                    File.Move(temporary, aliasExe, true);
                }
                VerifiedAliases[xrayExe] = Stamp(xrayExe) + "|" + Stamp(aliasExe);
                return aliasExe;
            } catch (IOException) {
                // A running image is locked by Windows. Never fall back to an unverified stale alias.
                return File.Exists(aliasExe) && IsSameFileContent(xrayExe, aliasExe) ? aliasExe : xrayExe;
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    // Xray builds are reproducible (fixed timestamp) and sizes can repeat across versions, so compare by hash
    private static bool IsSameFileContent(string path1, string path2)
    {
        if (new FileInfo(path1).Length != new FileInfo(path2).Length)
        {
            return false;
        }
        using var stream1 = File.OpenRead(path1);
        using var stream2 = File.OpenRead(path2);
        return SHA256.HashData(stream1).AsSpan().SequenceEqual(SHA256.HashData(stream2));
    }

    public List<ECoreType> GetCheckUpdateCoreTypes()
    {
        var lst = new List<ECoreType>();

        if (IsCheckUpdateSupported(ECoreType.v2rayN))
        {
            lst.Add(ECoreType.v2rayN);
        }

        lst.Add(ECoreType.Xray);
        lst.Add(ECoreType.sing_box);
        lst.Add(ECoreType.usque);

        if (RuntimeInformation.ProcessArchitecture != Architecture.X86)
        {
            lst.Add(ECoreType.mihomo);
            lst.Add(ECoreType.aether);
        }

        return lst;
    }

    public bool IsCheckUpdateSupported(ECoreType type)
    {
        return type switch
        {
            ECoreType.v2rayN => !Utils.IsPackagedInstall(),
            ECoreType.Xray => true,
            ECoreType.mihomo => true,
            ECoreType.sing_box => true,
            ECoreType.usque => true,
            ECoreType.aether => true,
            _ => false,
        };
    }

    public bool GetCheckPreRelease(ECoreType type, bool preRelease)
    {
        return type switch
        {
            ECoreType.v2rayN => preRelease,
            ECoreType.Xray => preRelease,
            _ => false,
        };
    }

    private void InitCoreInfo()
    {
        var urlN = GetCoreUrl(ECoreType.v2rayN);
        var urlXray = GetCoreUrl(ECoreType.Xray);
        var urlMihomo = GetCoreUrl(ECoreType.mihomo);
        var urlSingbox = GetCoreUrl(ECoreType.sing_box);
        var urlUsque = GetCoreUrl(ECoreType.usque);
        var urlAether = GetCoreUrl(ECoreType.aether);

        _coreInfo =
        [
            new CoreInfo
                {
                    CoreType = ECoreType.v2rayN,
                    Url = GetCoreUrl(ECoreType.v2rayN),
                    ReleaseApiUrl = urlN.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "5.1.97",
                    DownloadUrlWin64 = urlN + "/download/v{0}/DicodePing-{0}-windows-x64-portable.zip",
                    DownloadUrlWin32 = urlN + "/download/v{0}/DicodePing-{0}-windows-x86-portable.zip",
                    DownloadUrlLinux64 = urlN + "/download/v{0}/DicodePing-{0}-linux-x64-portable.zip",
                    DownloadUrlOSX64 = urlN + "/download/v{0}/DicodePing-{0}-macos-x64-portable.zip",
                    DownloadUrlOSXArm64 = urlN + "/download/v{0}/DicodePing-{0}-macos-arm64-portable.zip",
                },

                new CoreInfo
                {
                    CoreType = ECoreType.v2fly,
                    CoreExes = ["v2ray"],
                    Arguments = "{0}",
                    Url = GetCoreUrl(ECoreType.v2fly),
                    Match = "V2Ray",
                    VersionArg = "-version",
                    Environment = new Dictionary<string, string?>()
                    {
                        { Global.V2RayLocalAsset, Utils.GetBinPath("") },
                    },
                },

                new CoreInfo
                {
                    CoreType = ECoreType.v2fly_v5,
                    CoreExes = ["v2ray"],
                    Arguments = "run -c {0} -format jsonv5",
                    Url = GetCoreUrl(ECoreType.v2fly_v5),
                    Match = "V2Ray",
                    VersionArg = "version",
                    Environment = new Dictionary<string, string?>()
                    {
                        { Global.V2RayLocalAsset, Utils.GetBinPath("") },
                    },
                },

                new CoreInfo
                {
                    CoreType = ECoreType.Xray,
                    CoreExes = ["xray"],
                    Arguments = "run -c {0}",
                    Url = GetCoreUrl(ECoreType.Xray),
                    ReleaseApiUrl = urlXray.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "26.12.27",
                    DownloadUrlWin64 = urlXray + "/download/{0}/Xray-windows-64.zip",
                    DownloadUrlWin32 = urlXray + "/download/{0}/Xray-windows-32.zip",
                    DownloadUrlWinArm64 = urlXray + "/download/{0}/Xray-windows-arm64-v8a.zip",
                    DownloadUrlLinux64 = urlXray + "/download/{0}/Xray-linux-64.zip",
                    DownloadUrlLinuxArm64 = urlXray + "/download/{0}/Xray-linux-arm64-v8a.zip",
                    DownloadUrlLinuxRiscV64 = urlXray + "/download/{0}/Xray-linux-riscv64.zip",
                    DownloadUrlLinuxLoong64 = urlXray + "/download/{0}/Xray-linux-loong64.zip",
                    DownloadUrlOSX64 = urlXray + "/download/{0}/Xray-macos-64.zip",
                    DownloadUrlOSXArm64 = urlXray + "/download/{0}/Xray-macos-arm64-v8a.zip",
                    Match = "Xray",
                    VersionArg = "-version",
                    Environment = new Dictionary<string, string?>()
                    {
                        { Global.XrayLocalAsset, Utils.GetBinPath("") },
                        { Global.XrayLocalCert, Utils.GetBinPath("") },
                    },
                },

                new CoreInfo
                {
                    CoreType = ECoreType.mihomo,
                    CoreExes = GetMihomoCoreExes(),
                    Arguments = "-f {0}" + PortableMode(),
                    Url = GetCoreUrl(ECoreType.mihomo),
                    ReleaseApiUrl = urlMihomo.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "1.19.36",
                    DownloadUrlWin64 = urlMihomo + "/download/{0}/mihomo-windows-amd64-v1-{0}.zip",
                    DownloadUrlWin32 = urlMihomo + "/download/{0}/mihomo-windows-386-{0}.zip",
                    DownloadUrlWinArm64 = urlMihomo + "/download/{0}/mihomo-windows-arm64-{0}.zip",
                    DownloadUrlLinux64 = urlMihomo + "/download/{0}/mihomo-linux-amd64-v1-{0}.gz",
                    DownloadUrlLinuxArm64 = urlMihomo + "/download/{0}/mihomo-linux-arm64-{0}.gz",
                    DownloadUrlLinuxRiscV64 = urlMihomo + "/download/{0}/mihomo-linux-riscv64-{0}.gz",
                    DownloadUrlLinuxLoong64 = urlMihomo + "/download/{0}/mihomo-linux-loong64-abi2-{0}.gz",
                    DownloadUrlOSX64 = urlMihomo + "/download/{0}/mihomo-darwin-amd64-v1-{0}.gz",
                    DownloadUrlOSXArm64 = urlMihomo + "/download/{0}/mihomo-darwin-arm64-{0}.gz",
                    Match = "Mihomo",
                    VersionArg = "-v",
                },

                new CoreInfo
                {
                    CoreType = ECoreType.hysteria,
                    CoreExes = ["hysteria"],
                    Arguments = "",
                    Url = GetCoreUrl(ECoreType.hysteria),
                },

                new CoreInfo
                {
                    CoreType = ECoreType.naiveproxy,
                    CoreExes = [ "naive", "naiveproxy"],
                    Arguments = "{0}",
                    Url = GetCoreUrl(ECoreType.naiveproxy),
                },

                new CoreInfo
                {
                    CoreType = ECoreType.tuic,
                    CoreExes = ["tuic-client", "tuic"],
                    Arguments = "-c {0}",
                    Url = GetCoreUrl(ECoreType.tuic),
                },

                new CoreInfo
                {
                    CoreType = ECoreType.sing_box,
                    CoreExes = ["sing-box-client", "sing-box"],
                    Arguments = "run -c {0} --disable-color",
                    Url = GetCoreUrl(ECoreType.sing_box),

                    ReleaseApiUrl = urlSingbox.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "1.14.12",
                    DownloadUrlWin64 = Utils.IsLegacyWindows()
                        ? urlSingbox + "/download/{0}/sing-box-{1}-windows-amd64-legacy-windows-7.zip"
                        : urlSingbox + "/download/{0}/sing-box-{1}-windows-amd64.zip",
                    DownloadUrlWin32 = urlSingbox + "/download/{0}/sing-box-{1}-windows-386-legacy-windows-7.zip",
                    DownloadUrlWinArm64 = urlSingbox + "/download/{0}/sing-box-{1}-windows-arm64.zip",
                    DownloadUrlLinux64 = urlSingbox + "/download/{0}/sing-box-{1}-linux-amd64.tar.gz",
                    DownloadUrlLinuxArm64 = urlSingbox + "/download/{0}/sing-box-{1}-linux-arm64.tar.gz",
                    DownloadUrlLinuxRiscV64 = urlSingbox + "/download/{0}/sing-box-{1}-linux-riscv64.tar.gz",
                    DownloadUrlLinuxLoong64 = urlSingbox + "/download/{0}/sing-box-{1}-linux-loong64.tar.gz",
                    DownloadUrlOSX64 = urlSingbox + "/download/{0}/sing-box-{1}-darwin-amd64.tar.gz",
                    DownloadUrlOSXArm64 = urlSingbox + "/download/{0}/sing-box-{1}-darwin-arm64.tar.gz",
                    //LockedMaxVersion = new SemanticVersion(1, 14, int.MaxValue),
                    Match = "sing-box",
                    VersionArg = "version",
                },

                new CoreInfo
                {
                    CoreType = ECoreType.usque,
                    CoreExes = ["usque"],
                    Arguments = "",
                    Url = urlUsque,
                    ReleaseApiUrl = urlUsque.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "5.0.0",
                    DownloadUrlWin64 = urlUsque + "/download/{0}/usque_{1}_windows_amd64.zip",
                    DownloadUrlWin32 = urlUsque + "/download/{0}/usque_{1}_windows_386.zip",
                    DownloadUrlLinux64 = urlUsque + "/download/{0}/usque_{1}_linux_amd64.zip",
                    DownloadUrlOSX64 = urlUsque + "/download/{0}/usque_{1}_darwin_amd64.zip",
                    DownloadUrlOSXArm64 = urlUsque + "/download/{0}/usque_{1}_darwin_arm64.zip",
                    Match = "usque",
                    VersionArg = "version",
                },

                new CoreInfo
                {
                    CoreType = ECoreType.aether,
                    CoreExes = ["aether"],
                    Arguments = "",
                    Url = urlAether,
                    ReleaseApiUrl = urlAether.Replace(Global.GithubUrl, Global.GithubApiUrl),
                    PinnedVersion = "2.5.4",
                    DownloadUrlWin64 = urlAether + "/download/{0}/aether-windows-x86_64.zip",
                    DownloadUrlLinux64 = urlAether + "/download/{0}/aether-linux-x86_64.tar.gz",
                    DownloadUrlOSX64 = urlAether + "/download/{0}/aether-macos-x86_64.tar.gz",
                    DownloadUrlOSXArm64 = urlAether + "/download/{0}/aether-macos-arm64.tar.gz",
                    Match = "aether",
                    VersionArg = "--version",
                },

                new CoreInfo
                {
                    CoreType = ECoreType.juicity,
                    CoreExes = ["juicity-client", "juicity"],
                    Arguments = "run -c {0}",
                    Url = GetCoreUrl(ECoreType.juicity)
                },

                new CoreInfo
                {
                    CoreType = ECoreType.hysteria2,
                    CoreExes = ["hysteria-windows-amd64", "hysteria-linux-amd64", "hysteria"],
                    Arguments = "",
                    Url = GetCoreUrl(ECoreType.hysteria2),
                },

                new CoreInfo
                {
                    CoreType = ECoreType.brook,
                    CoreExes = ["brook_windows_amd64", "brook_linux_amd64", "brook"],
                    Arguments = " {0}",
                    Url = GetCoreUrl(ECoreType.brook),
                    AbsolutePath = true,
                },

                new CoreInfo
                {
                    CoreType = ECoreType.overtls,
                    CoreExes = [ "overtls-bin", "overtls"],
                    Arguments = "-r client -c {0}",
                    Url =  GetCoreUrl(ECoreType.overtls),
                    AbsolutePath = false,
                },

                new CoreInfo
                {
                    CoreType = ECoreType.shadowquic,
                    CoreExes = [ "shadowquic" ],
                    Arguments = "-c {0}",
                    Url =  GetCoreUrl(ECoreType.shadowquic),
                    AbsolutePath = false,
                },

                new CoreInfo
                {
                    CoreType = ECoreType.mieru,
                    CoreExes = [ "mieru" ],
                    Arguments = "run",
                    Url =  GetCoreUrl(ECoreType.mieru),
                    AbsolutePath = false,
                    Environment = new Dictionary<string, string?>()
                    {
                        { "MIERU_CONFIG_JSON_FILE", "{0}" },
                    },
                },
        ];
    }

    private static string PortableMode()
    {
        return $" -d {Utils.GetBinPath("").AppendQuotes()}";
    }

    private static string GetCoreUrl(ECoreType eCoreType)
    {
        return $"{Global.GithubUrl}/{Global.CoreUrls[eCoreType]}/releases";
    }

    private static List<string>? GetMihomoCoreExes()
    {
        var names = new List<string> { "mihomo" };

        if (Utils.IsWindows())
        {
            names.Add("mihomo-windows-amd64-v1");
            names.Add("mihomo-windows-amd64-compatible");
            names.Add("mihomo-windows-amd64");
            names.Add("mihomo-windows-arm64");
        }
        else if (Utils.IsLinux())
        {
            names.Add("mihomo-linux-amd64-v1");
            names.Add("mihomo-linux-amd64");
            names.Add("mihomo-linux-arm64");
            names.Add("mihomo-linux-riscv64");
            names.Add("mihomo-linux-loong64-abi2");
        }
        else if (Utils.IsMacOS())
        {
            names.Add("mihomo-darwin-amd64-v1");
            names.Add("mihomo-darwin-amd64");
            names.Add("mihomo-darwin-arm64");
        }

        names.Add("clash");


        return names;
    }
}

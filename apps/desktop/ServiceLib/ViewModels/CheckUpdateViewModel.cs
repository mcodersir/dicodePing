namespace ServiceLib.ViewModels;

public partial class CheckUpdateViewModel : MyReactiveObject
{
    private const string _geo = "GeoFiles";
    private readonly ECoreType _v2rayN = ECoreType.v2rayN;
    private List<CheckUpdateModel> _lstUpdated = [];
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private static readonly string _tag = "CheckUpdateViewModel";

    public EventChannel<RxVoid> ReloadRequested { get; } = new();

    public BulkObservableCollection<CheckUpdateModel> CheckUpdateModels { get; } = [];
    public ReactiveCommand<RxVoid, RxVoid> CheckUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CheckOnlyCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> GuidedAppNextCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> GuidedAppRetryCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenCoreUpdatesCmd { get; }
    [Reactive] public partial bool EnableCheckPreReleaseUpdate { get; set; }
    [Reactive] public partial bool IsUpdating { get; set; }
    [Reactive] public partial string RunStatus { get; set; }

    [Reactive] public partial int GuidedAppStep { get; set; }
    [Reactive] public partial bool IsGuidedAppBusy { get; set; }
    [Reactive] public partial bool HasGuidedAppUpdate { get; set; }
    [Reactive] public partial bool CanRetryGuidedApp { get; set; }
    [Reactive] public partial string GuidedAppSummary { get; set; }
    [Reactive] public partial string GuidedAppNotes { get; set; }
    [Reactive] public partial string GuidedAppPackage { get; set; }
    [Reactive] public partial double GuidedAppPercent { get; set; }
    [Reactive] public partial string GuidedAppProgressText { get; set; }

    private AppReleaseStepInfo? _guidedRelease;
    private string? _guidedPackageFile;

    public CheckUpdateViewModel()
    {
        _config = AppManager.Instance.Config;

        var canRun = this.WhenAnyValue(x => x.IsUpdating).Select(busy => !busy);
        CheckUpdateCmd = ReactiveCommand.CreateFromTask(() => RunAsync(install: true), canRun);
        CheckOnlyCmd = ReactiveCommand.CreateFromTask(() => RunAsync(install: false), canRun);
        var canGuided = this.WhenAnyValue(x => x.IsGuidedAppBusy, x => x.IsUpdating, (g, u) => !g && !u);
        GuidedAppNextCmd = ReactiveCommand.CreateFromTask(RunGuidedStepAsync, canGuided);
        GuidedAppRetryCmd = ReactiveCommand.CreateFromTask(CheckGuidedVersionAsync, canGuided);
        OpenCoreUpdatesCmd = ReactiveCommand.Create(() =>
        {
            AppEvents.OpenCoreUpdatesInModulesRequested.Publish(RxVoid.Default);
        });

        EnableCheckPreReleaseUpdate = _config.CheckUpdateItem.CheckPreReleaseUpdate;
        RunStatus = T("موارد دلخواه را انتخاب کنید. بررسی، چیزی نصب نمی‌کند.", "Select components. Check only does not install anything.");
        GuidedAppStep = 1;
        GuidedAppSummary = T(
            $"نسخهٔ فعلی: {Utils.GetVersionInfo()} · برای بررسی نسخهٔ جدید آماده است.",
            $"Current version: {Utils.GetVersionInfo()} · Ready to check for updates.");
        GuidedAppNotes = string.Empty;
        GuidedAppPackage = string.Empty;
        GuidedAppProgressText = string.Empty;
        this.WhenAnyValue(x => x.EnableCheckPreReleaseUpdate)
            .Skip(1).Subscribe(value => { _ = SaveUpdatePreferences(); });
        RefreshCheckUpdateItems();
    }

    private void RefreshCheckUpdateItems()
    {
        var models = CoreInfoManager.Instance.GetCheckUpdateCoreTypes()
                        .Select(t => GetCheckUpdateModel(t))
                        .ToList();

        if (models.All(x => x.CoreType != _v2rayN))
            models.Insert(0, GetCheckUpdateModel(_v2rayN));

        models.Add(GetGeoFileCheckUpdateModel());

        CheckUpdateModels.Clear();
        CheckUpdateModels.AddRange(models);
    }

    private CheckUpdateModel GetCheckUpdateModel(ECoreType coreType)
    {
        if (coreType == _v2rayN && !CoreInfoManager.Instance.IsCheckUpdateSupported(coreType))
        {
            return new()
            {
                IsSelected = false,
                IsSelectable = false,
                CoreType = coreType,
                IsGeoFile = false,
                Remarks = T("این نسخه را از مدیر بسته یا صفحهٔ دانلود به‌روز کنید.", "Update this installation through your package manager or Downloads."),
            };
        }

        if (coreType != _v2rayN && !IsRuntimeInstalled(coreType))
        {
            return new()
            {
                IsSelected = false,
                IsSelectable = false,
                CoreType = coreType,
                Remarks = T("هنوز نصب نیست. ابتدا از بخش هسته‌های اختیاری نصب کنید.", "Not installed. Install it from Optional cores first."),
            };
        }

        AppManager.Instance.LastCheckUpdateResults.TryGetValue(coreType, out var lastResult);
        return new()
        {
            IsSelected = _config.CheckUpdateItem.SelectedCoreTypes?.Contains(coreType.ToString()) ?? true,
            CoreType = coreType,
            IsGeoFile = false,
            Remarks = lastResult ?? T("هنوز بررسی نشده", "Not checked yet"),
        };
    }

    private CheckUpdateModel GetGeoFileCheckUpdateModel()
    {
        return new()
        {
            IsSelected = _config.CheckUpdateItem.SelectedCoreTypes?.Contains(_geo) ?? true,
            CoreType = null,
            IsGeoFile = true,
            Remarks = T("فایل‌های مسیریابی؛ با «نصب به‌روزرسانی» تازه می‌شوند.", "Routing data; refreshed by Install updates."),
        };
    }

    public void RefreshRuntimeAvailability()
    {
        foreach (var model in CheckUpdateModels.ToList())
        {
            if (model.CoreType is not { } core || core == _v2rayN || model.IsSelectable || !IsRuntimeInstalled(core))
                continue;
            CheckUpdateModels[CheckUpdateModels.IndexOf(model)] = GetCheckUpdateModel(core);
        }
    }

    private static bool IsRuntimeInstalled(ECoreType type)
    {
        var info = CoreInfoManager.Instance.GetCoreInfo(type);
        return info?.CoreExes?.Any(name => File.Exists(Utils.GetBinPath(Utils.GetExeName(name), type.ToString()))) == true;
    }

    private async Task SaveUpdatePreferences()
    {
        try
        {
            _config.CheckUpdateItem.CheckPreReleaseUpdate = EnableCheckPreReleaseUpdate;
            await ConfigHandler.SaveConfig(_config);
        }
        catch (Exception ex) { Logging.SaveLog(_tag, ex); }
    }

    private async Task RunAsync(bool install)
    {
        if (!_operationGate.Wait(0)) return;
        try
        {
            var selected = CheckUpdateModels.Where(x => x.IsSelectable && x.IsSelected == true).ToArray();
            if (selected.Length == 0)
            {
                RunStatus = T("حداقل یک مورد را انتخاب کنید.", "Select at least one component.");
                return;
            }

            IsUpdating = true;
            RunStatus = install
                ? T("در حال بررسی و نصب موارد انتخاب‌شده…", "Checking and installing selected updates…")
                : T("در حال بررسی نسخه‌ها…", "Checking versions…");
            _config.CheckUpdateItem.SelectedCoreTypes = selected.Select(x => x.CoreTypeForStorage).ToList();
            var preRelease = EnableCheckPreReleaseUpdate;
            await ConfigHandler.SaveConfig(_config);
            await Task.Run(() => install ? CheckUpdateTask(selected, preRelease) : CheckOnlyTask(selected, preRelease));
            RunStatus = T("کار تمام شد. نتیجهٔ هر مورد را در فهرست ببینید.", "Finished. See each component’s result below.");
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            RunStatus = T("به‌روزرسانی کامل نشد. نتیجهٔ موارد و گزارش را بررسی کنید.", "The operation did not complete. Check the component results and logs.");
        }
        finally
        {
            IsUpdating = false;
            _operationGate.Release();
        }
    }

    private static string T(string persian, string english) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? persian : english;

    private static string FailureIfEmpty(string? message) => !string.IsNullOrWhiteSpace(message) ? message
        : T("بررسی نسخه ناموفق بود. اتصال را بررسی و دوباره تلاش کنید.", "Could not check the release. Check your connection and retry.");

    private async Task CheckOnlyTask(CheckUpdateModel[] selected, bool preRelease)
    {
        foreach (var item in selected)
        {
            await UpdateView(item.CoreType, T("در حال بررسی…", "Checking…"));
            if (item.IsGeoFile || item.CoreType is null)
            {
                await UpdateView(null, T("فایل‌های مسیریابی نسخهٔ قابل مقایسه ندارند. برای تازه‌سازی، «نصب به‌روزرسانی» را بزنید.",
                    "Routing data has no comparable release version. Use Install updates to refresh it."));
                continue;
            }

            var updateService = new UpdateService(_config, (_, _) => Task.CompletedTask);
            var result = await updateService.CheckHasUpdateOnly(item.CoreType.Value, preRelease);
            var message = result.Success && result.Version != null
                ? string.Format(ResUI.MsgCheckUpdateHasNewVersion, DisplayCoreName(item.CoreType.Value), result.Version)
                : FailureIfEmpty(result.Msg);
            await UpdateView(item.CoreType, message);
        }
    }

    private async Task CheckUpdateTask(CheckUpdateModel[] selected, bool preRelease)
    {
        _lstUpdated = selected.Select(x => new CheckUpdateModel { CoreType = x.CoreType, IsGeoFile = x.IsGeoFile }).ToList();
        foreach (var item in selected)
        {
            var type = item.CoreType;
            await UpdateView(type, T("در حال بررسی…", "Checking…"));
            try
            {
                if (item.IsGeoFile)
                    await CheckUpdateGeo();
                else if (type == _v2rayN)
                    await CheckUpdateN(preRelease);
                else if (type.HasValue)
                    await CheckUpdateCore(item, CoreInfoManager.Instance.GetCheckPreRelease(type.Value, preRelease));
            }
            catch (Exception ex)
            {
                Logging.SaveLog(_tag, ex);
                await UpdateView(type, FailureIfEmpty(ex.Message));
            }
        }

        await UpdateFinished();
    }

    private void UpdatedPlusPlus(ECoreType? coreType, string fileName)
    {
        var item = _lstUpdated.FirstOrDefault(x => x.CoreType == coreType);
        if (item == null)
        {
            return;
        }
        item.IsFinished = true;
        if (!fileName.IsNullOrEmpty())
        {
            item.FileName = fileName;
        }
    }

    private async Task CheckUpdateGeo()
    {
        await new UpdateService(_config, (success, msg) => UpdateView(null, success
            ? T("تازه‌سازی فایل‌های مسیریابی تمام شد. برای جزئیات، گزارش را ببینید.",
                "Routing data refresh finished. See the log for details.")
            : FailureIfEmpty(msg))).UpdateGeoFileAll();
    }

    private async Task CheckUpdateN(bool preRelease)
    {
        if (!Utils.UpgradeAppExists(out _))
        {
            await UpdateView(_v2rayN, T("نصب‌کنندهٔ داخلی در این نسخه موجود نیست. از صفحهٔ دانلود به‌روز کنید.",
                "This build has no in-app installer. Update it from Downloads."));
            return;
        }

        await new UpdateService(_config, async (success, msg) =>
        {
            if (success)
                UpdatedPlusPlus(_v2rayN, msg);
            await UpdateView(_v2rayN, success
                ? T("دریافت شد؛ در حال آماده‌سازی نصب…", "Downloaded; preparing installation…")
                : FailureIfEmpty(msg));
        }).CheckUpdateGuiN(preRelease);
    }

    private async Task CheckUpdateCore(CheckUpdateModel model, bool preRelease)
    {
        if (!model.CoreType.HasValue) return;
        await new UpdateService(_config, async (success, msg) =>
        {
            if (success)
                UpdatedPlusPlus(model.CoreType, msg);
            await UpdateView(model.CoreType, success
                ? T("دریافت شد؛ در انتظار اعمال به‌روزرسانی…", "Downloaded; waiting to apply update…")
                : FailureIfEmpty(msg));
        }).CheckUpdateCore(model.CoreType.Value, preRelease);
    }

    private async Task UpdateFinished()
    {
        var coreArtifacts = _lstUpdated.Where(x => x is { IsFinished: true, IsGeoFile: false } &&
            x.CoreType != _v2rayN && !string.IsNullOrWhiteSpace(x.FileName) && File.Exists(x.FileName)).ToArray();
        if (coreArtifacts.Length > 0)
        {
            try
            {
                await UpdateFinishedResult(false);
                await UpgradeCore(coreArtifacts);
            }
            finally
            {
                RxSchedulers.MainThreadScheduler.Schedule(() => ReloadRequested.Publish());
            }
        }

        if (_lstUpdated.Any(x => x is { IsFinished: true } && x.CoreType == _v2rayN && !string.IsNullOrWhiteSpace(x.FileName)))
            await UpgradeN();
    }

    public async Task UpdateFinishedResult(bool blReload)
    {
        if (blReload)
        {
            ReloadRequested.Publish();
        }
        else
        {
            await CoreManager.Instance.CoreStop();
        }
    }

    private async Task UpgradeN()
    {
        try
        {
            var fileName = _lstUpdated.FirstOrDefault(x => x.CoreType == _v2rayN)?.FileName;
            if (fileName.IsNullOrEmpty())
            {
                return;
            }
            if (!Utils.UpgradeAppExists(out var upgradeFileName))
            {
                await UpdateView(_v2rayN, ResUI.UpgradeAppNotExistTip);
                NoticeManager.Instance.SendMessageAndEnqueue(ResUI.UpgradeAppNotExistTip);
                Logging.SaveLog("UpgradeApp does not exist");
                return;
            }

            var id = ProcUtils.ProcessStart(upgradeFileName, fileName, Utils.StartupPath());
            if (id > 0)
            {
                await AppManager.Instance.AppExitAsync(true);
            }
            else
            {
                await UpdateView(_v2rayN, T("نصب‌کننده اجرا نشد. از صفحهٔ دانلود استفاده کنید.",
                    "The installer could not start. Use Downloads instead."));
            }
        }
        catch (Exception ex)
        {
            await UpdateView(_v2rayN, ex.Message);
        }
    }

    private async Task UpgradeCore(IEnumerable<CheckUpdateModel> artifacts)
    {
        foreach (var item in artifacts)
        {
            if (item.FileName.IsNullOrEmpty() || item.IsGeoFile)
            {
                continue;
            }

            var fileName = item.FileName;
            if (!File.Exists(fileName))
            {
                continue;
            }

            var coreTypeStr = item.CoreType?.ToString() ?? "";
            var toPath = Utils.GetBinPath("", coreTypeStr);

            if (fileName.Contains(".tar.gz"))
            {
                FileUtils.DecompressTarFile(fileName, toPath);
                var dir = new DirectoryInfo(toPath);
                if (dir.Exists)
                {
                    foreach (var subDir in dir.GetDirectories())
                    {
                        FileUtils.CopyDirectory(subDir.FullName, toPath, false, true);
                        subDir.Delete(true);
                    }
                }
            }
            else if (fileName.Contains(".gz"))
            {
                FileUtils.DecompressFile(fileName, toPath, coreTypeStr);
            }
            else
            {
                if (!FileUtils.ZipExtractToFile(fileName, toPath, "geo"))
                {
                    await UpdateView(item.CoreType, T("باز کردن فایل به‌روزرسانی ناموفق بود.", "The update archive could not be opened."));
                    continue;
                }
                if (item.CoreType == ECoreType.mihomo)
                {
                    var entry = FileUtils.GetFilesFromZip(fileName)?.Select(Path.GetFileName).FirstOrDefault(x => x != null && x.StartsWith("mihomo", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                    if (entry is not null) File.Copy(Path.Combine(toPath, entry), Path.Combine(toPath, "mihomo.exe"), true);
                }
            }

            if (Utils.IsNonWindows())
            {
                var filesList = new DirectoryInfo(toPath).GetFiles().Select(u => u.FullName).ToList();
                foreach (var file in filesList)
                {
                    await Utils.SetLinuxChmod(Path.Combine(toPath, coreTypeStr.ToLower()));
                }
            }

            await UpdateView(item.CoreType, ResUI.MsgUpdateV2rayCoreSuccessfully);

            if (File.Exists(fileName))
            {
                File.Delete(fileName);
            }
        }
    }

    private async Task UpdateView(ECoreType? coreType, string msg)
    {
        var item = new CheckUpdateModel()
        {
            CoreType = coreType,
            IsGeoFile = coreType == null,
            Remarks = msg,
        };

        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            _ = UpdateViewResult(item);
        });
        await Task.CompletedTask;
    }

    private static string DisplayCoreName(ECoreType coreType) => coreType == ECoreType.v2rayN
        ? Global.AppName
        : coreType.ToString();

    private async Task RunGuidedStepAsync()
    {
        switch (GuidedAppStep)
        {
            case 2 when HasGuidedAppUpdate && _guidedRelease is not null:
                await DownloadGuidedAppPackageAsync();
                break;
            case 4 when !string.IsNullOrWhiteSpace(_guidedPackageFile) && File.Exists(_guidedPackageFile):
                await InstallGuidedAppPackageAsync();
                break;
            default:
                await CheckGuidedVersionAsync();
                break;
        }
    }

    private async Task CheckGuidedVersionAsync()
    {
        if (!_operationGate.Wait(0)) return;
        IsGuidedAppBusy = true;
        CanRetryGuidedApp = false;
        GuidedAppStep = 1;
        GuidedAppPercent = 0;
        GuidedAppProgressText = T("در حال بررسی آخرین نسخه…", "Checking latest release…");
        try
        {
            var service = new CoreStoreUpdateService();
            var info = await service.FetchAppReleaseStepAsync(_config, EnableCheckPreReleaseUpdate, CancellationToken.None);
            _guidedRelease = info;
            GuidedAppPackage = info.PlatformPackageName;
            if (info.LatestVersion is null)
            {
                HasGuidedAppUpdate = false;
                CanRetryGuidedApp = true;
                GuidedAppSummary = T("بررسی نسخهٔ جدید انجام نشد. اتصال اینترنت را بررسی کنید.", "Could not check the latest release. Check your connection.");
                GuidedAppNotes = string.Empty;
                GuidedAppProgressText = string.Empty;
                return;
            }

            if (!info.HasUpdate)
            {
                HasGuidedAppUpdate = false;
                GuidedAppStep = 1;
                GuidedAppSummary = T(
                    $"برنامه به‌روز است (نسخهٔ {info.CurrentVersion}).",
                    $"You are on the latest version ({info.CurrentVersion}).");
                GuidedAppNotes = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                    ? T("تغییراتی ثبت نشده است.", "No release notes available.")
                    : info.ReleaseNotes;
                GuidedAppProgressText = string.Empty;
                return;
            }

            HasGuidedAppUpdate = true;
            GuidedAppStep = 2;
            GuidedAppSummary = T(
                $"نسخهٔ جدید {info.LatestVersion} موجود است (فعلی: {info.CurrentVersion}).",
                $"Version {info.LatestVersion} is available (installed: {info.CurrentVersion}).");
            GuidedAppNotes = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                ? T("نسخهٔ تازه آمادهٔ دریافت و راستی‌آزمایی است.", "New release is ready to download and verify.")
                : info.ReleaseNotes;
            GuidedAppProgressText = string.Empty;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            CanRetryGuidedApp = true;
            GuidedAppSummary = T("خطا در بررسی نسخه. دوباره تلاش کنید.", "Failed to check release. Try again.");
            GuidedAppProgressText = FailureIfEmpty(ex.Message);
        }
        finally
        {
            IsGuidedAppBusy = false;
            _operationGate.Release();
        }
    }

    private async Task DownloadGuidedAppPackageAsync()
    {
        if (_guidedRelease is null || !_operationGate.Wait(0)) return;
        IsGuidedAppBusy = true;
        CanRetryGuidedApp = false;
        GuidedAppStep = 3;
        GuidedAppPercent = 0;
        GuidedAppProgressText = T("در حال دریافت بستهٔ به‌روزرسانی…", "Downloading update package…");
        var destination = Utils.GetTempPath($"app-update-{Guid.NewGuid():N}.zip");
        try
        {
            var service = new CoreStoreUpdateService();
            await service.DownloadAppUpdatePackageAsync(_config, _guidedRelease, destination,
                new Progress<CoreStoreProgress>(p =>
                {
                    RxSchedulers.MainThreadScheduler.Schedule(() =>
                    {
                        GuidedAppPercent = p.Percent;
                        GuidedAppProgressText = p.Verifying
                            ? T("در حال راستی‌آزمایی SHA-256…", "Verifying SHA-256 checksum…")
                            : p.Detail;
                    });
                }), CancellationToken.None);

            _guidedPackageFile = destination;
            GuidedAppStep = 4;
            GuidedAppPercent = 100;
            var hasSha = !string.IsNullOrWhiteSpace(_guidedRelease.ExpectedSha256);
            GuidedAppSummary = hasSha
                ? T("بسته دریافت و با SHA-256 راستی‌آزمایی شد. آمادهٔ نصب و راه‌اندازی مجدد است.",
                    "Package downloaded and SHA-256 verified. Ready to install and restart.")
                : T("بسته دریافت و ساختار آن راستی‌آزمایی شد. آمادهٔ نصب و راه‌اندازی مجدد است.",
                    "Package downloaded and archive verified. Ready to install and restart.");
            GuidedAppProgressText = T("راستی‌آزمایی کامل شد.", "Verification complete.");
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            try { if (File.Exists(destination)) File.Delete(destination); } catch { }
            CanRetryGuidedApp = true;
            GuidedAppStep = 2;
            GuidedAppSummary = T("دریافت یا راستی‌آزمایی بسته کامل نشد. می‌توانید دوباره تلاش کنید یا دانلود رسمی را باز کنید.",
                "Download or verification failed. Retry or use Official downloads.");
            GuidedAppProgressText = FailureIfEmpty(ex.Message);
        }
        finally
        {
            IsGuidedAppBusy = false;
            _operationGate.Release();
        }
    }

    private async Task InstallGuidedAppPackageAsync()
    {
        if (string.IsNullOrWhiteSpace(_guidedPackageFile) || !File.Exists(_guidedPackageFile))
        {
            CanRetryGuidedApp = true;
            return;
        }
        if (!CoreInfoManager.Instance.IsCheckUpdateSupported(_v2rayN) || !Utils.UpgradeAppExists(out var upgradeFileName))
        {
            GuidedAppSummary = T(
                "نصب خودکار برای این بستهٔ نصبی در دسترس نیست؛ فایل از پوشهٔ دانلود یا صفحهٔ انتشار قابل اجراست.",
                "In-app installer is unavailable for this package format; use Official downloads.");
            return;
        }

        var id = ProcUtils.ProcessStart(upgradeFileName, Utils.UrlEncode(_guidedPackageFile), Utils.StartupPath());
        if (id > 0)
        {
            await AppManager.Instance.AppExitAsync(true);
        }
        else
        {
            CanRetryGuidedApp = true;
            GuidedAppSummary = T("اجرای نصب‌کننده ناموفق بود. از دانلود رسمی استفاده کنید.",
                "Could not launch the installer. Use Official downloads instead.");
        }
    }

    public async Task UpdateViewResult(CheckUpdateModel model)
    {
        var found = CheckUpdateModels.FirstOrDefault(t => t.CoreType == model.CoreType && t.IsGeoFile == model.IsGeoFile);
        if (found == null)
        {
            return;
        }
        found.Remarks = model.Remarks;
        await Task.CompletedTask;
    }
}

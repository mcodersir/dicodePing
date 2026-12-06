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
    [Reactive] public partial bool EnableCheckPreReleaseUpdate { get; set; }
    [Reactive] public partial bool IsUpdating { get; set; }
    [Reactive] public partial string RunStatus { get; set; }

    public CheckUpdateViewModel()
    {
        _config = AppManager.Instance.Config;

        var canRun = this.WhenAnyValue(x => x.IsUpdating).Select(busy => !busy);
        CheckUpdateCmd = ReactiveCommand.CreateFromTask(() => RunAsync(install: true), canRun);
        CheckOnlyCmd = ReactiveCommand.CreateFromTask(() => RunAsync(install: false), canRun);

        EnableCheckPreReleaseUpdate = _config.CheckUpdateItem.CheckPreReleaseUpdate;
        RunStatus = T("موارد دلخواه را انتخاب کنید. بررسی، چیزی نصب نمی‌کند.", "Select components. Check only does not install anything.");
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

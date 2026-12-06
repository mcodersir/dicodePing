using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView : UserControl
{
    private readonly Config _config;
    internal event Action? ManualRoutingEditorRequested;
    internal event Action? SecureDnsEditorRequested;
    private readonly DesktopModuleManager _modules = DesktopModuleManager.Instance;
    private readonly CheckBox _basicCheck;
    private readonly TextBlock _basicCheckDetails;
    private readonly TextBlock _basicCheckCaption = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Func<Task> _refreshCapabilityUi;
    private readonly ToggleSwitch _adBlock = new() { Name = "modulesAdBlock" };
    private readonly ToggleSwitch _routeCheck = new() { Name = "modulesRouteCheck" };
    private readonly ToggleSwitch _trackers = new() { Name = "modulesTrackerBlock" };
    private readonly ToggleSwitch _udp443 = new() { Name = "modulesUdp443" };
    private readonly TextBlock _error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<DesktopConnectionModule, TextBlock> _badges = [];
    private readonly Dictionary<DesktopConnectionModule, ToggleSwitch> _switches;
    private readonly TextBlock _active = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _automaticCheck = new()
    {
        Name = "modulesAutomaticCheckStatus", TextWrapping = TextWrapping.Wrap, FontSize = 12,
    };
    private readonly TextBlock _routeHistoryTitle = new()
    {
        Name = "modulesRouteHistoryHeading", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold,
    };
    private readonly TextBlock _routeHistoryDescription = new()
    {
        Name = "modulesRouteHistoryDescription", TextWrapping = TextWrapping.Wrap, FontSize = 12,
    };
    private readonly Button _clearRouteHistory = new() { Name = "modulesClearRouteHistory", IsEnabled = false };
    private readonly StackPanel _routeHistory = new() { Name = "modulesRouteHistory", Spacing = 5 };
    private DesktopModuleCapability _capability = new(null, null, false, false, Unknown: true);
    private bool _syncing;
    private (DesktopModulePreferenceVersion Saved, DesktopSmartEnginePreferences Previous)? _undo;
    private DesktopModuleRouteObservation _qualifiedRoute;
    private long _capabilityRequest;

    private sealed record DisplayedProposal(
        DesktopModuleRouteObservation Route, DesktopModuleCapability Capability,
        DesktopModulePreferenceVersion Baseline, DesktopSmartEngineProposal Preview);

    private DesktopModuleRouteObservation SelectedRoute => DesktopModuleRouteObservation.Capture(_config);

    private static bool IsCurrentRoute(DesktopModuleRouteObservation route) => route.IsCurrent(AppManager.Instance.Config);

    private DesktopModuleCapability CurrentCapability =>
        IsCurrentRoute(_qualifiedRoute)
            ? WithCurrentMeasurement(_qualifiedRoute, _capability)
            : new(null, null, SelectedRoute.Tun, false, Unknown: true);

    private static DesktopModuleCapability WithCurrentMeasurement(
        DesktopModuleRouteObservation route, DesktopModuleCapability capability) =>
        capability with
        {
            RouteMeasurementReady = !capability.Unknown && capability.Core is { } core &&
                CoreManager.Instance.HasConfirmedAutomaticCheckRoute(route, core),
        };

    public ConnectionModulesView(Config config, CheckBox basicCheck, TextBlock basicCheckDetails)
    {
        _config = config;
        _basicCheck = basicCheck;
        _basicCheckDetails = basicCheckDetails;
        _basicCheck.Content = _basicCheckCaption;
        _switches = new()
        {
            [DesktopConnectionModule.Advertising] = _adBlock, [DesktopConnectionModule.Tracking] = _trackers,
            [DesktopConnectionModule.RouteCheck] = _routeCheck, [DesktopConnectionModule.Udp443] = _udp443,
        };
        var title = Text("ماژول‌ها", "Modules", 22);
        title.FontWeight = FontWeight.SemiBold;
        var locationLab = new Button
        {
            Name = "modulesLocationLab",
            IsEnabled = _modules.CanOpenLocalLab,
            Content = FoxUi.T("باز کردن ابزار آزمایش", "Open location lab"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        locationLab.Click += async (_, _) =>
        {
            if (locationLab.IsEnabled && TopLevel.GetTopLevel(this) is Window owner)
            {
                locationLab.IsEnabled = false;
                try
                {
                    await _modules.OpenLocalLabAsync(submit => new LocationSimulationWindow(submit).ShowDialog(owner));
                }
                finally { locationLab.IsEnabled = _modules.CanOpenLocalLab; }
            }
        };
        var search = new TextBox { Name = "modulesSearch", PlaceholderText = FoxUi.T("جست‌وجوی ماژول‌ها", "Search modules"), MaxLength = 100 };
        var filters = new ComboBox { Name = "modulesFilter", MinHeight = 40 };
        filters.ItemsSource = new[] { FoxUi.T("همه", "All"), FoxUi.T("سازگار با مسیر انتخابی", "Compatible with selected route"), FoxUi.T("انتخاب‌شده", "Selected preferences") };
        filters.SelectedIndex = 0;
        var refresh = new Button { Name = "modulesRefresh", Content = FoxUi.T("به‌روزرسانی وضعیت و سازگاری", "Refresh status and compatibility") };
        Avalonia.Automation.AutomationProperties.SetName(search, search.PlaceholderText);
        Avalonia.Automation.AutomationProperties.SetName(filters, FoxUi.T("فیلتر ماژول‌ها", "Filter modules"));
        var smartProfiles = new (DesktopSmartEngineProfile Mode, string Name)[]
        {
            (DesktopSmartEngineProfile.Performance, FoxUi.T("کارایی", "Performance")),
            (DesktopSmartEngineProfile.Balanced, FoxUi.T("متعادل", "Balanced")),
            (DesktopSmartEngineProfile.Security, FoxUi.T("امنیت", "Security")),
            (DesktopSmartEngineProfile.Stability, FoxUi.T("پایداری", "Stability")),
            (DesktopSmartEngineProfile.Custom, FoxUi.T("سفارشی", "Custom")),
        };
        var smartMode = new ComboBox
        {
            Name = "modulesSmartProfile",
            MinHeight = 40,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            ItemsSource = smartProfiles.Select(profile => profile.Name).ToArray(),
            SelectedIndex = smartProfiles.Length - 1,
        };
        var smartSummary = new TextBlock { Name = "modulesSmartSummary", TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var smartRows = new StackPanel { Name = "modulesSmartRows", Spacing = 6 };
        var smartReview = new Button
        {
            Name = "modulesSmartReview",
            Content = FoxUi.T("بازبینی پیشنهادها", "Review suggestions"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var smartCancel = new Button
        {
            Name = "modulesSmartCancel",
            Content = FoxUi.T("لغو بازبینی", "Cancel review"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            IsVisible = false,
        };
        var smartApply = new Button
        {
            Name = "modulesSmartApply",
            Content = FoxUi.T("تأیید و ذخیرهٔ پیشنهادها", "Confirm and save suggestions"),
            IsVisible = false,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        foreach (var button in new[] { smartReview, smartApply, smartCancel })
            Avalonia.Automation.AutomationProperties.SetName(button, button.Content?.ToString());
        var undo = new Button
        {
            Name = "modulesUndo", Content = FoxUi.T("بازگردانی آخرین تغییر", "Undo last change"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var smartResult = Text("", "");
        smartResult.Name = "modulesSmartResult";
        smartResult.IsVisible = false;
        DisplayedProposal? displayed = null;
        DisplayedProposal? underReview = null;
        CancellationTokenSource? activeApply = null;
        var smartCard = Card("◎", "پیشنهاد هوشمند ماژول‌ها", "Smart Engine preview",
            "انتخاب حالت یا بازبینی چیزی ذخیره نمی‌کند. تأیید، فقط پیشنهادهای سازگار را برای اتصال سازگار بعدی ذخیره می‌کند و اتصال فعلی را دوباره راه نمی‌اندازد. اگر بررسی خودکار را روشن کنید، پس از اتصال یک درخواست به مقصد تست تأخیرِ تنظیم‌شده فرستاده می‌شود.",
            "Choosing a profile or reviewing saves nothing. Confirmation stores eligible preferences for the next compatible connection without restarting the current one. Enabling the automatic check sends one request to the configured delay-test destination after connecting.",
            smartMode);
        ((StackPanel)smartCard.Child!).Children.Add(smartSummary);
        ((StackPanel)smartCard.Child!).Children.Add(smartRows);
        ((StackPanel)smartCard.Child!).Children.Add(smartReview);
        ((StackPanel)smartCard.Child!).Children.Add(smartApply);
        ((StackPanel)smartCard.Child!).Children.Add(smartCancel);
        ((StackPanel)smartCard.Child!).Children.Add(undo);
        ((StackPanel)smartCard.Child!).Children.Add(smartResult);
        var privacyHeading = Text("حریم خصوصی", "Privacy", 17);
        var routeHeading = Text("اتصال", "Connection", 17);
        var labHeading = Text("ابزار آزمایشی", "Experimental tool", 17);
        var empty = Text("ماژولی با این فیلتر پیدا نشد.", "No modules match these filters.");
        var privacy = new[]
        {
            Make(DesktopConnectionModule.Advertising, "⊘", "مسدودسازی دامنه‌های تبلیغاتی", "Block advertising domains",
                "چند دامنهٔ منتخب تبلیغاتی را می‌بندد. تبلیغات داخل ویدیو را تضمینی حذف نمی‌کند.",
                "Blocks selected ad domains. This does not guarantee in-video ad removal."),
            Make(DesktopConnectionModule.Tracking, "◇", "مسدودسازی ردیاب‌های منتخب", "Block selected trackers",
                "فقط چند دامنهٔ تحلیلی منتخب مسدود می‌شوند.",
                "Only selected analytics domains are blocked."),
        };
        var route = new[]
        {
            Make(DesktopConnectionModule.RouteCheck, "◎", "بررسی خودکار مسیر", "Automatic route check",
                "پس از اتصال یک درخواست از مسیر متصل به مقصد تست تأخیرِ تنظیم‌شده می‌فرستد. موقعیت IP را بررسی نمی‌کند. بررسی ضروری آغاز اتصال جداست.",
                "Sends one delay request through the connected route to the configured test destination, without an IP location lookup. The mandatory startup health check is separate."),
            Make(DesktopConnectionModule.Udp443, "⇥", "مسدودسازی UDP روی پورت ۴۴۳", "Block UDP 443",
                "برای عیب‌یابی HTTP/3؛ ممکن است روی برنامه‌های وابسته به این پورت اثر بگذارد.",
                "Troubleshoot HTTP/3. Apps that rely on this port may be affected."),
        };
        var lab = Card("⌖", "آزمایش موقعیت GPS", "GPS location lab",
            "مختصات دلخواه را در صفحهٔ آزمایش داخلی امتحان کنید. این ابزار GPS سیستم، مرورگر اصلی یا IP را تغییر نمی‌دهد.",
            "Test custom coordinates in a local browser fixture. This does not change system GPS, your main browser, or your IP.", locationLab);
        var reportButton = new Button
        {
            Name = "modulesConnectionReport",
            IsEnabled = ConnectionReportSave.IsAvailable,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var report = Card("▤", "گزارش اتصال", "Connection report",
            "فقط نتایج بررسی‌های اخیر اتصال را به‌صورت ZIP ذخیره می‌کند؛ لاگ خام، آدرس و اطلاعات حساب ندارد. چیزی ارسال نمی‌شود.",
            "Saves only recent connection checks to a ZIP, without raw logs, addresses, or account details. Nothing is sent.", reportButton);
        const string reportCaption = "DicodeLoc.DicodeExportConnectionReport";
        reportButton.Bind(Button.ContentProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(reportCaption));
        reportButton.Bind(Avalonia.Automation.AutomationProperties.NameProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(reportCaption));
        reportButton.Click += async (_, _) => await ConnectionReportSave.SaveAsync(reportButton);

        var primaryLifecycle = BuildPrimaryLifecycleCard();
        var manualRouting = BuildManualRoutingCard();
        var secureDns = BuildSecureDnsCard();
        var coreSelection = BuildCoreSelectionCard();
        var troubleshooter = BuildTroubleshooterCard();
        var structure = BuildConfigStructureCard();
        var exceptions = BuildManagedFilterExceptionsCard();
        Border? recovery = null;
        recovery = BuildModuleRecoveryCard(UpdateAndFilter);
        var stack = new StackPanel { MaxWidth = 720, Spacing = 10, Margin = new Thickness(4, 6, 8, 12),
            Children = { title, _active, search, filters, refresh, smartCard, recovery, privacyHeading } };
        foreach (var card in privacy) stack.Children.Add(card.Card);
        stack.Children.Add(exceptions);
        stack.Children.Add(routeHeading);
        foreach (var card in route) stack.Children.Add(card.Card);
        stack.Children.Add(primaryLifecycle);
        stack.Children.Add(manualRouting);
        stack.Children.Add(secureDns);
        stack.Children.Add(coreSelection);
        stack.Children.Add(troubleshooter);
        stack.Children.Add(report);
        stack.Children.Add(structure);
        stack.Children.Add(labHeading); stack.Children.Add(lab); stack.Children.Add(empty); stack.Children.Add(_error);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = stack,
        };

        _error.Text = FoxUi.T("ذخیرهٔ تنظیمات انجام نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
        void Filter()
        {
            var query = SearchKey(search.Text);
            smartCard.IsVisible = _modules.CanReviewSmartEngine && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("پیشنهاد هوشمند ماژول‌ها smart engine presets").Contains(query, StringComparison.OrdinalIgnoreCase));
            foreach (var item in privacy.Concat(route))
                item.Card.IsVisible =
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => CurrentCapability.Evaluate(item.Id) is var availability &&
                            (DesktopModuleCapability.AllowsPreference(availability) ||
                                availability == DesktopModuleCompatibility.AlreadyEnforced),
                        2 => Read(item.Id),
                        _ => true,
                    });
            exceptions.IsVisible = (filters.SelectedIndex != 2 || _config.GuiItem.ReadModulePreferences().ManagedFilterExceptions != 0) &&
                (filters.SelectedIndex != 1 || CurrentCapability.Evaluate(DesktopConnectionModule.Advertising) == DesktopModuleCompatibility.Supported ||
                    CurrentCapability.Evaluate(DesktopConnectionModule.Tracking) == DesktopModuleCompatibility.Supported) &&
                (query.Length == 0 || SearchKey("استثناهای مسدودسازی تبلیغات و ردیاب‌ها filter exceptions advertising trackers")
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
            privacyHeading.IsVisible = exceptions.IsVisible || privacy.Any(item => item.Card.IsVisible);
            routeHeading.IsVisible = route.Any(item => item.Card.IsVisible);
            labHeading.IsVisible = lab.IsVisible = filters.SelectedIndex == 0 &&
                (query.Length == 0 || "آزمایش موقعیت GPS Location lab".Contains(query, StringComparison.OrdinalIgnoreCase));
            primaryLifecycle.IsVisible = filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("وضعیت محلی هسته عیب یابی core health local lifecycle troubleshoot").Contains(query, StringComparison.OrdinalIgnoreCase));
            troubleshooter.IsVisible = _modules.CanInspectTroubleshooting && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("عیب‌یابی محلی اتصال local connection troubleshooter").Contains(query, StringComparison.OrdinalIgnoreCase));
            manualRouting.IsVisible = _modules.CanOpenManualRouting && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("قوانین مسیریابی دستی manual routing rules " + (_modules.CanInspectSavedIranRouting ? IranRoutingSearchTerms : "")).Contains(query, StringComparison.OrdinalIgnoreCase));
            secureDns.IsVisible = _modules.CanOpenSecureDns && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("دی ان اس رمزگذاری‌شده encrypted secure dns doh dot doq").Contains(query, StringComparison.OrdinalIgnoreCase));
            coreSelection.IsVisible = _modules.CanInspectCoreSelection && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("انتخاب هوشمند هسته automatic smart core selection").Contains(query, StringComparison.OrdinalIgnoreCase));
            report.IsVisible = filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("گزارش اتصال عیب یابی connection diagnostics report").Contains(query, StringComparison.OrdinalIgnoreCase));
            if (recovery is not null) recovery.IsVisible = filters.SelectedIndex == 0 &&
                (query.Length == 0 || SearchKey("بازیابی ذخیره نقطه بازگشت module settings recovery checkpoint").Contains(query, StringComparison.OrdinalIgnoreCase));
            structure.IsVisible = filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("بررسی ساختار کانفیگ JSON configuration structure check").Contains(query, StringComparison.OrdinalIgnoreCase));
            empty.IsVisible = !smartCard.IsVisible && !privacyHeading.IsVisible && !routeHeading.IsVisible && !labHeading.IsVisible &&
                !primaryLifecycle.IsVisible && !troubleshooter.IsVisible && !manualRouting.IsVisible && !secureDns.IsVisible && !coreSelection.IsVisible && !report.IsVisible && !structure.IsVisible && recovery?.IsVisible != true;
        }

        (DesktopConnectionModule Id, Border Card, string Search) Make(DesktopConnectionModule id, string icon,
            string fa, string en, string faInfo, string enInfo)
        {
            var badge = new TextBlock { Name = $"modulesStatus{id}", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            _badges[id] = badge;
            var card = Card(icon, fa, en, faInfo, enInfo, _switches[id]);
            var content = (StackPanel)card.Child!;
            content.Children.Add(badge);
            if (id == DesktopConnectionModule.RouteCheck)
            {
                content.Children.Add(_automaticCheck);
                if (_modules.CanReadRouteHistory)
                {
                    Avalonia.Automation.AutomationProperties.SetHeadingLevel(_routeHistoryTitle, 3);
                    content.Children.Add(_routeHistoryTitle);
                    content.Children.Add(_routeHistoryDescription);
                    content.Children.Add(_routeHistory);
                    _clearRouteHistory.Click += (_, _) =>
                    {
                        if (!_clearRouteHistory.IsEnabled) return;
                        _modules.ClearRecentRouteChecks();
                        UpdateRouteHistory();
                    };
                    content.Children.Add(_clearRouteHistory);
                }
            }
            var terms = id == DesktopConnectionModule.RouteCheck && _modules.CanReadRouteHistory
                ? " تاریخچهٔ کیفیت اتصال نتیجهٔ بررسی مسیر connection quality history recent route results" : "";
            return (id, card, SearchKey($"{fa} {en} {faInfo} {enInfo}{terms}"));
        }

        void UpdateAndFilter()
        {
            UpdateStatus();
            Filter();
            smartMode.IsEnabled = !_syncing && underReview is null;
            refresh.IsEnabled = !_syncing && underReview is null;

            var index = smartMode.SelectedIndex;
            var mode = index >= 0 && index < smartProfiles.Length ? smartProfiles[index].Mode : DesktopSmartEngineProfile.Custom;
            var baseline = _config.GuiItem.ReadModulePreferences();
            var capability = CurrentCapability;
            var preview = DesktopSmartEnginePlanner.Preview(mode, baseline.Values, capability);
            displayed = new(SelectedRoute, capability, baseline, preview);
            smartReview.IsVisible = underReview is null;
            smartReview.IsEnabled = _modules.CanReviewSmartEngine && !_syncing && underReview is null &&
                preview.Rows.Any(row => row.EligibleChange.HasValue);
            smartApply.IsVisible = smartCancel.IsVisible = underReview is not null;
            smartApply.IsEnabled = smartCancel.IsEnabled = _modules.CanReviewSmartEngine && !_syncing && underReview is not null;
            undo.IsEnabled = _modules.CanReviewSmartEngine && !_syncing && underReview is null &&
                _undo is { } history && ReferenceEquals(history.Saved, baseline);

            smartSummary.Text = underReview is not null
                ? FoxUi.T("این پیشنهادها برای بازبینی ثابت شده‌اند. هنوز چیزی ذخیره نشده است.",
                    "These are the fixed suggestions under review. Nothing has been saved yet.")
                : preview.Rows.Any(row => row.EligibleChange.HasValue)
                    ? FoxUi.T("پیشنهادهای قابل تغییر برای مسیر بررسی‌شده. وضعیت فعلی اتصال اندازه‌گیری نشده است.",
                        "Suggestions available for the checked route. Current connection effects have not been measured.")
                    : FoxUi.T("برای مسیر بررسی‌شده تغییری پیشنهاد نمی‌شود.", "No changes are suggested for the checked route.");
            smartRows.Children.Clear();
            foreach (var row in (underReview?.Preview ?? preview).Rows)
            {
                var line = new TextBlock
                {
                    Name = $"modulesSmart{row.Module}",
                    Text = FormatSmartRow(row),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                };
                smartRows.Children.Add(line);
            }
        }

        async Task RefreshAndUpdate()
        {
            if (_syncing) return;
            var task = RefreshCapability();
            UpdateAndFilter();
            await task;
            UpdateAndFilter();
        }

        search.TextChanged += (_, _) => Filter();
        filters.SelectionChanged += (_, _) => Filter();
        smartMode.SelectionChanged += async (_, _) =>
        {
            smartResult.IsVisible = false;
            await RefreshAndUpdate();
        };
        smartReview.Click += (_, _) =>
        {
            if (_syncing || !smartReview.IsEnabled || underReview is not null ||
                displayed is not { } plan || !plan.Preview.Rows.Any(row => row.EligibleChange.HasValue))
                return;
            underReview = plan;
            smartResult.IsVisible = false;
            UpdateAndFilter();
            smartCancel.Focus();
        };
        smartCancel.Click += (_, _) =>
        {
            if (_syncing || !smartCancel.IsEnabled || underReview is null) return;
            underReview = null;
            smartResult.Text = FoxUi.T("بازبینی لغو شد؛ چیزی ذخیره نشد.", "Review cancelled; nothing was saved.");
            smartResult.IsVisible = true;
            UpdateAndFilter();
            smartReview.Focus();
        };
        smartApply.Click += async (_, _) =>
        {
            // Never replace a reviewed plan with the one most recently computed in the background.
            if (_syncing || !smartApply.IsEnabled || underReview is not { } accepted) return;
            underReview = null;
            smartResult.IsVisible = false;
            _syncing = true;
            using var cancel = new CancellationTokenSource();
            activeApply = cancel;
            UpdateAndFilter();
            var saved = false;
            var changed = false;
            try
            {
                bool SameSelection() => !cancel.IsCancellationRequested && IsCurrentRoute(accepted.Route);
                async Task<bool> IsStillQualified()
                {
                    if (!SameSelection()) return false;
                    DesktopModuleCapability fresh;
                    try
                    {
                        fresh = await ReadCapability(accepted.Route)
                            .WaitAsync(TimeSpan.FromSeconds(3), cancel.Token).ConfigureAwait(false);
                    }
                    catch (TimeoutException) { return false; }
                    catch (OperationCanceledException) { return false; }
                    return SameSelection() && fresh == accepted.Capability &&
                        DesktopSmartEnginePlanner.Preview(accepted.Preview.Profile, accepted.Baseline.Values, fresh)
                            .Rows.SequenceEqual(accepted.Preview.Rows);
                }

                bool SameBaseline() => ReferenceEquals(accepted.Baseline, _config.GuiItem.ReadModulePreferences());
                if (SameBaseline() && await IsStillQualified())
                {
                    var choices = accepted.Baseline.Values;
                    foreach (var row in accepted.Preview.Rows)
                        if (row.EligibleChange is { } value && DesktopModuleCapability.AllowsPreference(row.Compatibility))
                            choices = _modules.ApplyChoice(choices, row.Module, value);

                    var commit = await ConfigHandler.CommitDesktopModulePreferences(
                        _config, accepted.Baseline, choices, accepted.Capability, SameSelection, cancel.Token, IsStillQualified);
                    saved = commit is not null;
                    if (commit is not null) _undo = (commit, accepted.Baseline.Values);
                }
                changed = !saved && (!SameBaseline() || !await IsStillQualified());
            }
            finally
            {
                activeApply = null;
                if (!cancel.IsCancellationRequested)
                {
                    await RefreshCapability();
                    SyncControls();
                    smartResult.Text = saved
                        ? FoxUi.T("پیشنهادها ذخیره شدند؛ اتصال فعلی تغییری نکرد.", "Suggestions saved; the current connection was not changed.")
                        : changed
                            ? FoxUi.T("مسیر یا تنظیمات تغییر کرده است. پیش‌نمایش تازه را بررسی کنید.", "The route or preferences changed. Review the refreshed preview.")
                            : FoxUi.T("تنظیمات ذخیره نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
                    smartResult.IsVisible = true;
                }
                _syncing = false;
                UpdateAndFilter();
            }
        };
        undo.Click += async (_, _) =>
        {
            if (_syncing || !undo.IsEnabled || _undo is not { } entry ||
                !ReferenceEquals(entry.Saved, _config.GuiItem.ReadModulePreferences())) return;
            _syncing = true;
            UpdateAndFilter();
            try
            {
                var restored = await ConfigHandler.CommitDesktopModulePreferences(
                    _config, entry.Saved, entry.Previous, route: null);
                if (restored is not null) _undo = null;
                smartResult.Text = restored is not null
                    ? FoxUi.T("آخرین تغییر برگردانده شد؛ اتصال فعلی تغییری نکرد.", "Last change undone; the current connection was not changed.")
                    : FoxUi.T("بازگردانی انجام نشد. وضعیت تازه را بررسی کنید.", "Undo did not complete. Review the current settings.");
                smartResult.IsVisible = true;
            }
            finally
            {
                SyncControls();
                _syncing = false;
                UpdateAndFilter();
            }
        };
        IDisposable? statusLocale = null;
        AttachedToVisualTree += (_, _) => statusLocale ??= DesktopLiveLanguage.WatchCaptions(this, UpdateStatus);
        DetachedFromVisualTree += (_, _) =>
        {
            statusLocale?.Dispose();
            statusLocale = null;
            underReview = null;
            activeApply?.Cancel();
        };
        _refreshCapabilityUi = RefreshAndUpdate;
        refresh.Click += async (_, _) => await RefreshAndUpdate();
        AttachedToVisualTree += async (_, _) => await RefreshAndUpdate();
        foreach (var (module, control) in _switches)
            control.IsCheckedChanged += async (_, _) => await Change(module, control.IsChecked == true, UpdateAndFilter);
        _basicCheck.IsCheckedChanged += async (_, _) => await Change(DesktopConnectionModule.RouteCheck, _basicCheck.IsChecked == true, UpdateAndFilter);
        _syncing = true;
        SyncControls();
        _syncing = false;
        UpdateAndFilter();
    }

    internal Task RefreshForBasicSettingsAsync() => _refreshCapabilityUi();

    private async Task RefreshCapability()
    {
        var route = SelectedRoute;
        var tun = route.Tun;
        var request = ++_capabilityRequest;
        _qualifiedRoute = route;
        _capability = new(null, null, tun, false, Unknown: true);
        var capability = await ReadCapability(route);
        if (request == _capabilityRequest && IsCurrentRoute(route))
            _capability = capability;
    }

    private static async Task<DesktopModuleCapability> ReadCapability(DesktopModuleRouteObservation route)
    {
        var selected = route.Selected;
        var tun = route.Tun;
        if (!IsCurrentRoute(route)) return new(null, null, tun, false, Unknown: true);
        try
        {
            if (string.IsNullOrEmpty(selected))
                return new(null, null, tun, false);
            var app = AppManager.Instance;
            var item = await app.GetProfileItem(selected).ConfigureAwait(false);
            if (item is null)
                return new(null, null, tun, false, Unknown: true);
            var choice = app.GetProfileCoreSelection(item, item.ConfigType);
            var core = choice.Core;
            var template = core is ECoreType.Xray or ECoreType.sing_box
                ? await app.GetFullConfigTemplateItem(core).ConfigureAwait(false) : null;
            if (app.GetProfileCoreSelection(item, item.ConfigType) == choice && IsCurrentRoute(route))
                return WithCurrentMeasurement(route, new(item.ConfigType, core, tun,
                    template is { Enabled: true } && !string.IsNullOrWhiteSpace(tun ? template.TunConfig : template.Config),
                    ManagedElsewhere: DesktopModuleManager.IsManagedFox(item) || app.Config.EntryHopItem.Applies(item),
                    TunPermission: tun && OperatingSystem.IsWindows() ? Utils.IsAdministrator() : null,
                    CoreSelection: choice));
        }
        catch (Exception)
        {
            // A missing/inaccessible profile store is not a supported path.
        }
        return new(null, null, tun, false, Unknown: true);
    }

    private bool Read(DesktopConnectionModule module) => _config.GuiItem.ReadModulePreferences().Values.Get(module);

    private void UpdateStatus()
    {
        _active.Text = CoreManager.Instance.IsRunning
            ? FoxUi.T("در آخرین بررسی اتصال فعال بود. اثر ماژول‌ها روی آن تأیید نشده؛ ذخیره اتصال را قطع نمی‌کند.",
                "At last check the current connection was running. Effective module rules have not been verified; saving does not restart it.")
            : FoxUi.T("اتصال فعال نیست. تنظیم‌ها مربوط به اتصال سازگار بعدی‌اند.",
                "No active connection. Preferences apply to the next compatible connection.");
        _automaticCheck.Text = FoxUi.T("آخرین بررسی خودکار هنگام به‌روزرسانی وضعیت: ", "Last automatic check at refresh: ")
            + (ConnectionHandler.ReadAutomaticRouteCheckStatus() switch
            {
                AutomaticRouteCheckStatus.NoActiveConnection => FoxUi.T("اتصال فعالی وجود نداشت.", "No active connection."),
                AutomaticRouteCheckStatus.Replied => FoxUi.T("مسیر به بررسی پاسخ داد.", "The route responded to the check."),
                AutomaticRouteCheckStatus.NoResult => FoxUi.T("بررسی نتیجه‌ای نداشت.", "The check returned no result."),
                AutomaticRouteCheckStatus.Cancelled => FoxUi.T("بررسی لغو شد.", "The check was cancelled."),
                AutomaticRouteCheckStatus.Error => FoxUi.T("بررسی کامل نشد.", "The check did not complete."),
                _ => FoxUi.T("برای این اتصال هنوز نتیجه‌ای ثبت نشده است.", "No completed check for this connection."),
            });
        UpdateRouteHistory();
        UpdateManualRoutingSummary();
        UpdateSecureDnsSummary();
        var filterStartup = CoreManager.Instance.ReadManagedFilterStartup();
        foreach (var (module, badge) in _badges)
        {
            var compatibility = CurrentCapability.Evaluate(module);
            var reason = module == DesktopConnectionModule.RouteCheck && compatibility == DesktopModuleCompatibility.Supported
                ? FoxUi.T("در آخرین به‌روزرسانی، اتصال همین پروفایل برای سنجش آماده بود. این صفحه سنجش تازه‌ای اجرا نمی‌کند.",
                    "At last refresh, this profile had a ready connection for measurement. This view does not run a new check.")
                : CapabilityReason(compatibility);
            var saved = Read(module);
            badge.Text = (saved ? FoxUi.T("تنظیم ذخیره‌شده: روشن", "Saved preference: on") :
                FoxUi.T("تنظیم ذخیره‌شده: خاموش", "Saved preference: off")) + " · " + reason;
            if (module == DesktopConnectionModule.Advertising)
                badge.Text += "\n" + FilterStartupDetails(filterStartup.Advertising, saved, advertising: true);
            if (module == DesktopConnectionModule.Tracking)
                badge.Text += "\n" + FilterStartupDetails(filterStartup.Tracking, saved, advertising: false);
            if (module == DesktopConnectionModule.Udp443)
                badge.Text += "\n" + UdpStartupDetails(filterStartup.Udp443, saved);
            var canToggle = !_syncing && (saved || DesktopModuleCapability.AllowsPreference(compatibility));
            _switches[module].IsEnabled = canToggle;
            if (module == DesktopConnectionModule.RouteCheck)
                UpdateBasicRouteCheck(canToggle, reason);
        }
    }

    private static string FilterStartupDetails(DesktopManagedFilterConfiguration startup, bool saved, bool advertising)
    {
        var details = FoxUi.T("در آخرین به‌روزرسانی وضعیت: ", "At last refresh: ") + (startup switch
        {
            DesktopManagedFilterConfiguration.RuleIncluded when advertising => FoxUi.T(
                "قانون تبلیغات در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The advertising rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.RuleIncluded => FoxUi.T(
                "قانون ردیاب در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The tracking rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.AllFamiliesExcepted when advertising => FoxUi.T(
                "هنگام اتصال همهٔ خانواده‌های تبلیغاتی در فهرست استثنا بودند؛ قانون تبلیغات اضافه نشد.",
                "At startup, all advertising families were excepted; no rule was added."),
            DesktopManagedFilterConfiguration.AllFamiliesExcepted => FoxUi.T(
                "هنگام اتصال همهٔ خانواده‌ها در فهرست استثنا بودند؛ قانون ردیاب اضافه نشد.",
                "At startup, all tracker families were excepted; no rule was added."),
            DesktopManagedFilterConfiguration.NotRequested =>
                FoxUi.T("هنگام اتصال این گزینه خاموش بود.", "This preference was off at startup."),
            _ when advertising => FoxUi.T("وضعیت قانون تبلیغات تأیید نشد.", "The advertising rule was unverified."),
            _ => FoxUi.T("وضعیت قانون ردیاب تأیید نشد.", "The tracking rule was unverified."),
        });

        if (startup != DesktopManagedFilterConfiguration.Unknown &&
            saved != (startup != DesktopManagedFilterConfiguration.NotRequested))
            details += " " + FoxUi.T("تغییر ذخیره‌شده در اتصال سازگار بعدی اعمال می‌شود.",
                "The saved change applies on the next compatible connection.");
        return details;
    }

    private static string UdpStartupDetails(DesktopManagedFilterConfiguration startup, bool saved)
    {
        var details = FoxUi.T("در آخرین به‌روزرسانی وضعیت: ", "At last refresh: ") + (startup switch
        {
            DesktopManagedFilterConfiguration.RuleIncluded => FoxUi.T(
                "قانون UDP/443 در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The UDP/443 rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.NotRequested => FoxUi.T(
                "هنگام اتصال این تنظیم خاموش بود.", "This preference was off at startup."),
            _ => FoxUi.T("وضعیت قانون UDP/443 برنامه تأیید نشد.", "The app's UDP/443 rule was unverified."),
        });
        if ((startup is DesktopManagedFilterConfiguration.RuleIncluded or DesktopManagedFilterConfiguration.NotRequested) &&
            saved != (startup == DesktopManagedFilterConfiguration.RuleIncluded))
            details += " " + FoxUi.T("تغییر ذخیره‌شده در اتصال سازگار بعدی اعمال می‌شود.",
                "The saved change applies on the next compatible connection.");
        return details;
    }

    private void UpdateBasicRouteCheck(bool canToggle, string reason)
    {
        var caption = FoxUi.T("سنجش خودکار تأخیر پس از اتصال", "Automatically check latency after connecting");
        var details = FoxUi.T(
            "در اتصال سازگار بعدی، تأخیر مقصد تست یک بار سنجیده می‌شود. موقعیت IP بررسی نمی‌شود و ذخیرهٔ این گزینه اتصال را از نو برقرار نمی‌کند.",
            "Measures delay to the configured test destination once on the next compatible connection. Does not look up IP location or reconnect when saved.");
        _basicCheck.IsEnabled = canToggle;
        _basicCheckCaption.Text = caption;
        _basicCheckDetails.Text = details + " " + reason;
        Avalonia.Automation.AutomationProperties.SetName(_basicCheck, caption);
        Avalonia.Automation.AutomationProperties.SetHelpText(_basicCheck, _basicCheckDetails.Text);
    }

    private void UpdateRouteHistory()
    {
        if (!_modules.CanReadRouteHistory) return;
        _routeHistoryTitle.Text = FoxUi.T("نتیجهٔ بررسی‌های اخیر مسیر", "Recent route checks");
        _routeHistoryDescription.Text = FoxUi.T(
            "تا ۶ بررسی خودکار اخیر، از تازه‌ترین. این زمان فقط برای مقصد تست تنظیم‌شده است، نه سرعت سایت‌ها. اینجا تست جدیدی اجرا نمی‌شود و تاریخچه با بستن برنامه پاک می‌شود.",
            "Up to six automatic checks, newest first. Times are for the configured check destination, not website speed. This view runs no new checks. History clears when the app closes.");
        var clearCaption = FoxUi.T("پاک‌کردن تاریخچه", "Clear check history");
        _clearRouteHistory.Content = clearCaption;
        Avalonia.Automation.AutomationProperties.SetName(_clearRouteHistory, clearCaption);
        _routeHistory.Children.Clear();
        var rows = _modules.ReadRecentRouteChecks();
        _clearRouteHistory.IsEnabled = rows.Count != 0;
        if (rows.Count == 0)
        {
            _routeHistory.Children.Add(Text("هنوز نتیجه‌ای از بررسی مسیر ثبت نشده است.", "No route check results yet.", 12));
            return;
        }
        foreach (var row in rows)
        {
            var label = row switch
            {
                { Outcome: DesktopRouteCheckOutcome.Responded, ResponseTimeMs: int ms } =>
                    Text($"زمان پاسخ مقصد تست تنظیم‌شده: {ms} میلی‌ثانیه", $"Configured check response time: {ms} ms", 12),
                { Outcome: DesktopRouteCheckOutcome.Failed } =>
                    Text("بررسی کامل نشد.", "The check did not complete.", 12),
                _ => Text("بررسی نتیجه‌ای نداشت.", "The check returned no result.", 12),
            };
            _routeHistory.Children.Add(label);
        }
    }

    private void SyncControls()
    {
        var choices = _config.GuiItem.ReadModulePreferences().Values;
        _adBlock.IsChecked = choices.Advertising;
        _trackers.IsChecked = choices.Tracking;
        _udp443.IsChecked = choices.Udp443;
        _routeCheck.IsChecked = _basicCheck.IsChecked = choices.RouteCheck;
    }

    private async Task Change(DesktopConnectionModule module, bool enabled, Action refreshView)
    {
        var expected = _config.GuiItem.ReadModulePreferences();
        if (_syncing || expected.Values.Get(module) == enabled) return;
        var clickedRoute = _qualifiedRoute;
        _syncing = true;
        try
        {
            refreshView();
            await RefreshCapability();
            if (!enabled || (IsCurrentRoute(clickedRoute) &&
                DesktopModuleCapability.AllowsPreference(CurrentCapability.Evaluate(module))))
            {
                var capability = CurrentCapability;
                var proposed = _modules.ApplyChoice(expected.Values, module, enabled);
                bool SameSelection() => IsCurrentRoute(clickedRoute);
                async Task<bool> IsStillQualified() => SameSelection() &&
                    await ReadCapability(clickedRoute).ConfigureAwait(false) == capability && SameSelection();
                var commit = await ConfigHandler.CommitDesktopModulePreferences(_config, expected, proposed,
                    capability, !enabled ? null : SameSelection, confirmBeforeCommit: !enabled ? null : IsStillQualified);
                _error.IsVisible = commit is null;
                if (commit is not null) _undo = (commit, expected.Values);
            }
        }
        finally
        {
            SyncControls();
            _syncing = false;
            refreshView();
        }
    }

    private static string CapabilityReason(DesktopModuleCompatibility compatibility) => compatibility switch
    {
        DesktopModuleCompatibility.NextConnection => FoxUi.T(
            "برای اتصال سازگار بعدی قابل تنظیم است؛ اکنون مسیر آماده‌ای برای سنجش تأیید نشده.",
            "Available for the next compatible connection; no ready route for measurement is confirmed now."),
        DesktopModuleCompatibility.NoSelection => FoxUi.T("ابتدا یک پروفایل انتخاب کنید.", "Select a profile first."),
        DesktopModuleCompatibility.ImportedJson => FoxUi.T("JSON یا قالب سفارشی تغییر نمی‌کند.", "Imported JSON or a custom template is not modified."),
        DesktopModuleCompatibility.ComplexRoute => FoxUi.T("زنجیرهٔ پراکسی یا گروه مسیر تأیید نشده است.", "Proxy chains and route groups are not qualified."),
        DesktopModuleCompatibility.OtherCore => FoxUi.T("فقط مسیرهای داخلی Xray و sing-box پشتیبانی می‌شوند.", "Only app-generated Xray and sing-box routes are supported."),
        DesktopModuleCompatibility.AlreadyEnforced => FoxUi.T("TUN سازگار از قبل UDP/443 را مسدود می‌کند؛ این گزینه در TUN تغییری ایجاد نمی‌کند.",
            "The managed TUN route already blocks UDP/443; this preference does not change it."),
        DesktopModuleCompatibility.PermissionRequired => FoxUi.T("برای TUN ویندوز دسترسی مدیر لازم است.", "Windows TUN requires Administrator permission."),
        DesktopModuleCompatibility.UnknownContext => FoxUi.T("سازگاری مسیر مشخص نیست. دوباره بررسی کنید.", "Selected-route compatibility is unknown. Refresh to try again."),
        _ => FoxUi.T("مسیر انتخابی برای اتصال بعدی سازگار است.", "Selected route is compatible for the next connection."),
    };

    private static string FormatSmartRow(DesktopSmartEngineProposalRow row)
    {
        var name = row.Module switch
        {
            DesktopConnectionModule.Advertising => FoxUi.T("دامنه‌های تبلیغاتی", "Advertising domains"),
            DesktopConnectionModule.Tracking => FoxUi.T("ردیاب‌های منتخب", "Selected trackers"),
            DesktopConnectionModule.RouteCheck => FoxUi.T("بررسی اختیاری مسیر", "Optional route check"),
            _ => "UDP/443",
        };
        var saved = FoxUi.T("ذخیره‌شده", "Saved") + ": " + OnOff(row.Saved);
        var change = row switch
        {
            { EligibleChange: bool enabled, Timing: DesktopSmartEngineTiming.NextGeneratedConnection } =>
                FoxUi.T("پیشنهاد", "Suggested") + ": " + OnOff(enabled) + " · " +
                FoxUi.T("در اتصال داخلی بعدی", "Next app-generated connection"),
            { EligibleChange: bool enabled, Timing: DesktopSmartEngineTiming.NextRouteReady } =>
                FoxUi.T("پیشنهاد", "Suggested") + ": " + OnOff(enabled) + " · " +
                FoxUi.T("در بررسی اختیاری اتصال بعدی", "Next connection’s optional route check"),
            { Requested: bool requested } when !DesktopModuleCapability.AllowsPreference(row.Compatibility) =>
                FoxUi.T("پیشنهاد در دسترس نیست", "Suggestion unavailable") + " (" + OnOff(requested) + ") · " +
                CapabilityReason(row.Compatibility),
            { Requested: not null } => FoxUi.T("از قبل مطابق پیشنهاد است", "Already matches suggestion"),
            _ => FoxUi.T("بدون تغییر", "Keep current preference"),
        };
        return $"{name} · {saved} · {change}";

        static string OnOff(bool value) => value ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off");
    }

    private static string SearchKey(string? text) =>
        (text ?? "").Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("\u200c", "", StringComparison.Ordinal);

    private static TextBlock Text(string fa, string en, double size = 14) =>
        new() { Text = FoxUi.T(fa, en), FontSize = size, TextWrapping = TextWrapping.Wrap };

    private static Border Card(string icon, string fa, string en, string faDescription, string enDescription, Control? accessory = null)
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8 };
        var title = Text(fa, en, 16);
        title.FontWeight = FontWeight.SemiBold;
        Grid.SetColumn(title, 1);
        heading.Children.Add(new TextBlock { Text = icon, FontSize = 17 });
        heading.Children.Add(title);
        var body = new StackPanel { Spacing = 6, Children = { heading, Text(faDescription, enDescription) } };
        if (accessory is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(accessory, title.Text);
            body.Children.Add(accessory);
        }
        return new Border { Classes = { "DicodeCard" }, Padding = new Thickness(12), Child = body };
    }
}

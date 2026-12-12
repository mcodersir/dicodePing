using v2rayN.Desktop.Common;
using System.Text.Json.Nodes;
using ServiceLib.Services;
using Avalonia.Layout;
using Avalonia.Input.Platform;

namespace v2rayN.Desktop.Views;

public static class FoxUi
{
    public const string Icon = "M4,3 L8,7 L12,5 L16,7 L20,3 L22,13 L17,19 L12,22 L7,19 L2,13 Z M8,12 L10,14 M16,12 L14,14 M10,18 L14,18";
    public static string T(string fa, string en) => (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa" ? fa : en;
    public static string Error(Exception e) => e is FoxException f ? f.Code switch {
        "account_not_found" => T("حساب Mozilla با این ایمیل پیدا نشد؛ ابتدا در سایت موزیلا حساب بسازید.", "No Mozilla account exists for this email. Create one on Mozilla’s website first."),
        "credentials" => T("ایمیل یا رمز عبور درست نیست.", "Incorrect email or password."),
        "vault_unreadable" => T("صندوق حساب‌های روباه روی این دستگاه باز نشد. از تب حساب‌ها گزینهٔ بازیابی ورود را انتخاب کنید.", "This device could not open the Fox account vault. Open the account tab to recover sign-in."),
        "login_required" => T("نشست حساب موزیلا منقضی یا رد شده است؛ دوباره وارد شوید.", "Your Mozilla session expired or was rejected. Sign in again."),
        "activation_required" => T("فعال‌سازی Firefox VPN رد شد؛ دوباره تلاش کنید یا وارد حساب شوید.", "Firefox VPN activation was rejected. Retry or sign in again."),
        "network" => T("ارتباط با سرویس برقرار نشد؛ اتصال اینترنت را بررسی کنید.", "Could not reach the provider. Check your connection."),
        "input" => T("اطلاعات واردشده معتبر نیست؛ ایمیل و کد تأیید را بررسی کنید.", "Invalid input. Check your email and verification code."),
        "missing_helper" => T("هسته روباه پیدا نشد؛ بسته کامل برنامه را نصب کنید.", "Fox helper is missing. Install the complete package."),
        "quota_exceeded" => T("سهمیه یا سقف درخواست حساب تمام شده؛ زمان بازنشانی را بررسی کنید.", "Account allowance or request limit reached. Check its reset date."),
        "verification_required" => T("حساب به تأیید در سایت Mozilla نیاز دارد. تأیید را کامل کنید و دوباره تلاش کنید.", "Complete Mozilla's interactive account verification, then retry."),
        "port_in_use" => T("پورت 7854 در اختیار پروکسی دیگری است؛ آن را ببندید یا کانفیگ SOCKS آن را انتخاب کنید.", "Port 7854 is occupied by another proxy. Stop it or use its SOCKS profile."),
        "unreachable" => T("هیچ مسیر روباه از آزمون واقعی عبور نکرد؛ اتصال مستقیم جایگزین نمی‌شود.", "No Firefox route passed the real traffic test; there is no direct fallback."),
        _ => T("عملیات روباه ناموفق بود؛ اطلاعات ورودی و اتصال را بررسی کنید.", f.Message)
    } : e.Message;
    public static string CountryLabel(string? value)
    {
        var code = value?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code)) return string.Empty; // Avalonia recycles containers with null content.
        if (code == "REC") return T("پیشنهادی · مسیر خودکار Mozilla", "Recommended · Mozilla anycast route");
        try { return new System.Globalization.RegionInfo(code).DisplayName + " · " + code; }
        catch (ArgumentException) { return code; }
    }
    public static Avalonia.Controls.Templates.FuncDataTemplate<string> CountryTemplate() =>
        new((value, _) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = {
            new CountryFlagIcon { SourceText = value, Width = 28, Height = 19 },
            new TextBlock { Text = CountryLabel(value), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
        } });
    public const string WindowsTutorial = "https://youtu.be/QIVCCkWo5SM";
    public static bool HasReportedAllowance(FoxAccount account) =>
        account.Info["quota_unlimited"] is JsonValue unlimited && unlimited.TryGetValue<bool>(out var value) && value
        || FoxQuota.From(QuotaNumber(account, "quota_max"), QuotaNumber(account, "quota_remaining")).HasValue;
    internal static long? QuotaNumber(FoxAccount account, string key) =>
        account.Info[key] is JsonValue entry && entry.TryGetValue<long>(out var value) ? value : null;
    public static string Quota(FoxAccount account)
    {
        var maximum = QuotaNumber(account, "quota_max"); var remaining = QuotaNumber(account, "quota_remaining");
        var allowance = FoxQuota.From(maximum, remaining);
        var text = account.Info["quota_unlimited"] is JsonValue unlimited && unlimited.TryGetValue<bool>(out var value) && value ? T("نامحدود", "Unlimited") : allowance is not { } quota ? string.Empty
            : T($"مصرف‌شده: \u2066{quota.Used / 1e9:0.##} GB\u2069 · باقی‌مانده: \u2066{quota.Remaining / 1e9:0.##} GB\u2069 از \u2066{quota.Maximum / 1e9:0.##} GB\u2069",
                $"Used: \u2066{quota.Used / 1e9:0.##} GB\u2069 · Remaining: \u2066{quota.Remaining / 1e9:0.##}\u2069 of \u2066{quota.Maximum / 1e9:0.##} GB\u2069");
        if (text.Length != 0 && QuotaNumber(account, "quota_reset") is > 0 and <= 253402300799L and var reset) text += " · " + T("بازنشانی: ", "Reset: ") + FoxDates.Format(DateTimeOffset.FromUnixTimeSeconds(reset).ToLocalTime());
        return text;
    }

    internal static void BindFlowDirection(Window window)
    {
        if (Application.Current is { } app)
        {
            window.Bind(Visual.FlowDirectionProperty, app.GetResourceObservable("DicodeLoc.FlowDirection"));
        }
        else
        {
            window.FlowDirection = T("fa", "en") == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }
}
public sealed class FoxWindow : Window
{
    public FoxWindow(MainWindowViewModel main)
    {
        Title = FoxUi.T("روباه · DicodePing", "Fox · DicodePing"); Width = 580; Height = 700; MinWidth = 320; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FoxUi.T("fa", "en") == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var accounts = new ComboBox { Name = "FoxAccountSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
        var status = new TextBlock { Name = "FoxStatus", TextWrapping = TextWrapping.Wrap }; var quota = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var quotaBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        var allowancePanel = new Border { Padding = new Thickness(16), Child = new StackPanel { Spacing = 10, Children = {
            new TextBlock { Text = FoxUi.T("سهمیهٔ روباه", "Fox allowance"), FontWeight = FontWeight.SemiBold }, quotaBar, quota
        } } };
        allowancePanel.Classes.Add("DicodeCard");
        var country = new FoxCountryPicker { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = FoxLocationCache.Read().Prepend("REC").Distinct().ToArray(), SelectedIndex = 0 };
        country.Name = "FoxCountrySelector"; country.ItemTemplate = FoxUi.CountryTemplate();
        var refresh = new Button { Content = FoxUi.T("بررسی حساب و افزودن/تازه‌سازی ساب", "Check account and sync subscription") };
        var connect = new Button { Content = FoxUi.T("اتصال به روباه", "Connect to Fox"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var copyProxy = new Button { Content = FoxUi.T("کپی لینک SOCKS روباه", "Copy Fox SOCKS link"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var remove = new Button { Content = FoxUi.T("حذف حساب و ساب از برنامه", "Remove local account and subscription") };
        foreach (var button in new[] { refresh, connect, copyProxy, remove }) { button.Content = new TextBlock { Text = button.Content?.ToString(), TextWrapping = TextWrapping.Wrap }; button.HorizontalAlignment = HorizontalAlignment.Stretch; }
        connect.MinHeight = 68; connect.CornerRadius = new CornerRadius(20);
        connect.HorizontalContentAlignment = HorizontalAlignment.Center;
        connect.Classes.Add("accent");
        connect.Classes.Add("DicodeConnectionAction");
        var steps = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeight.SemiBold };
        var browserLogin = new Button { Name = "FoxBrowserLogin", Content = FoxUi.T("ورود امن با مرورگر موزیلا", "Sign in on Mozilla’s page"), MinHeight = 60, HorizontalAlignment = HorizontalAlignment.Stretch };
        var credentialsPanel = new StackPanel { Spacing = 12, Children = {
            new TextBlock { Text = FoxUi.T("ورود یا ساخت حساب و کد تأیید را در صفحهٔ رسمی موزیلا کامل کنید.", "Complete sign-in, account creation and verification on Mozilla’s official page."), TextWrapping = TextWrapping.Wrap }, browserLogin } };
        var verificationPanel = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = FoxUi.T("ورود قبلی را در صفحهٔ رسمی موزیلا کامل کنید.", "Complete sign-in on Mozilla’s official page."), TextWrapping = TextWrapping.Wrap } } };
        var reauthenticate = new Button { Content = FoxUi.T("ورود مجدد به حساب", "Sign in again"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var tutorial = new Button { Name = "FoxWindowsTutorial", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new TextBlock { Text = FoxUi.T("ویدیوی راه‌اندازی روباه در ویندوز", "Fox setup video for Windows"), TextWrapping = TextWrapping.Wrap } };
        tutorial.Click += (_, _) => ServiceLib.Common.ProcUtils.ProcessStart(FoxUi.WindowsTutorial);
        var connectionPanel = new StackPanel { Spacing = 12, Children = {
            new TextBlock { Text = FoxUi.T("پس از ورود، سرور روباه در فهرست پروفایل‌ها هم قابل اتصال است.", "After sign-in, connect from the profile list or this page."), TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = FoxUi.T("کشور سرور", "Server country") }, country, copyProxy } };
        var warpHost = new ContentControl { IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var warpPrepare = new Button { Content = FoxUi.T("آماده‌سازی وارپ خودکار", "Prepare automatic WARP"),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var warpPreparation = new StackPanel { IsVisible = false, Spacing = 8, Children = {
            new TextBlock { Text = FoxUi.T(
                "وقتی وی‌پی‌ان قطع است، یک هویت جداگانهٔ کلادفلر برای مسیر پشتیبان روباه بسازید. ورود به حساب روباه تغییر نمی‌کند.",
                "While disconnected, prepare a separate Cloudflare WARP identity for Fox as a backup route. Your Fox sign-in is unchanged."),
                TextWrapping = TextWrapping.Wrap },
            warpPrepare,
        } };
        bool canPrepareWarp = false;
        var warpEnabled = FoxAutomaticWindowsWarpActivation.IsOptedIn();
        bool warpAvailable = false;
        int warpCheckGeneration = 0;
        (bool Available, bool Enabled, FoxEntryPresentation Status)? renderedWarp = null;
        var accountActions = new StackPanel { Spacing = 12, Children = { refresh, reauthenticate, remove } };
        var tabs = new TabControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var accountPrompt = new Button {
            Content = new TextBlock { Text = FoxUi.T("برای اتصال، یک حساب موزیلا اضافه یا تأیید کنید.", "Add or verify a Mozilla account to connect."), TextWrapping = TextWrapping.Wrap },
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        accountPrompt.Click += (_, _) => tabs.SelectedIndex = 1;
        var add = new Button { Content = FoxUi.T("افزودن حساب دیگر", "Add another account") };
        var back = new Button { Content = FoxUi.T("بازگشت به حساب‌ها", "Back to accounts") };
        var repair = new Button { Name = "FoxVaultRecover", Classes = { "accent" },
            Content = FoxUi.T("بازیابی ورود روباه", "Recover Fox sign-in") };
        var confirmRepair = new Button { Name = "FoxVaultConfirm", Classes = { "accent" },
            Content = FoxUi.T("پشتیبان بگیر و ادامه بده", "Keep a backup and continue") };
        var cancelRepair = new Button { Name = "FoxVaultCancel", Content = FoxUi.T("انصراف", "Cancel") };
        var repairDetail = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = FoxUi.T(
            "اطلاعات ورود قبلی باز نشد. برنامه از فایل قبلی نسخهٔ پشتیبان نگه می‌دارد. بعد فقط یک بار دوباره وارد موزیلا شوید.",
            "The saved sign-in could not be opened. DicodePing will keep a backup of the old file. Then sign in on Mozilla’s page once.") };
        var repairPanel = new Border { Name = "FoxVaultRecovery", Classes = { "DicodeCard" }, Padding = new Thickness(14),
            Child = new StackPanel { Spacing = 8, Children = {
                new TextBlock { Text = FoxUi.T("ورود روباه نیاز به بازیابی دارد", "Fox sign-in needs recovery"),
                    FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                repairDetail, repair, confirmRepair, cancelRepair,
            }} };
        var vaultUnreadable = false;
        var repairConfirmed = false;
        var adding = false; bool busy = false; bool connectPending = false;
        bool CurrentFoxConnected() => CoreManager.Instance.ActiveFoxAccountId is { } active
            && accounts.SelectedItem is FoxAccount selected && active == selected.Id;
        var connectLabel = new TextBlock { Name = "FoxConnectionLabel", FontSize = 21, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var connectCue = new StaticBusyCue { Name = "FoxConnectCue" };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(connectLabel, Avalonia.Automation.AutomationLiveSetting.Polite);
        var connectLayout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        connectLayout.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(FoxUi.Icon), Width = 24, Height = 24, Stretch = Stretch.Uniform, Stroke = new SolidColorBrush(Color.Parse("#C77739")), StrokeThickness = 1.8 });
        Grid.SetColumn(connectLabel, 1); connectLayout.Children.Add(connectLabel);
        Grid.SetColumn(connectCue, 2); connectLayout.Children.Add(connectCue);
        connect.Content = connectLayout;

        void Render() {
            var account = accounts.SelectedItem as FoxAccount;
            var pending = !adding && account?.Pending == true;
            var ready = account is not null && !account.Pending;
            credentialsPanel.IsVisible = !vaultUnreadable && (adding || account is null || pending);
            repairPanel.IsVisible = vaultUnreadable;
            repair.IsVisible = !repairConfirmed;
            confirmRepair.IsVisible = cancelRepair.IsVisible = repairConfirmed;
            repair.IsEnabled = confirmRepair.IsEnabled = cancelRepair.IsEnabled = !busy;
            browserLogin.IsEnabled = reauthenticate.IsEnabled = !busy && !vaultUnreadable;
            verificationPanel.IsVisible = pending;
            connectionPanel.IsVisible = ready;
            accountPrompt.IsVisible = !ready;
            accountActions.IsVisible = ready && !adding;
            add.IsVisible = !adding && account is not null;
            back.IsVisible = adding && accounts.ItemCount > 0;
            steps.Text = pending ? FoxUi.T("تأیید حساب", "Verify account")
                : credentialsPanel.IsVisible ? FoxUi.T("ورود به حساب", "Sign in") : FoxUi.T("مدیریت حساب فعال", "Manage the current account");
            connect.IsVisible = ready;
            allowancePanel.IsVisible = account is { Pending: false } && FoxUi.HasReportedAllowance(account);
            connectLabel.Text = connectPending ? FoxUi.T("در حال اتصال… · لغو", "Connecting… · Cancel") : CurrentFoxConnected() ? FoxUi.T("متصل · قطع اتصال", "Connected · Disconnect") : FoxUi.T("اتصال به روباه", "Connect to Fox");
            connect.Classes.Set("Connected", !connectPending && CurrentFoxConnected());
            connectCue.IsVisible = connectPending;
            connect.IsEnabled = ready && (!busy || connectPending || CurrentFoxConnected());
            var route = CurrentFoxConnected() ? CoreManager.Instance.ActiveFoxEntryRoute : null;
            var warpState = route switch {
                "fox-via-warp" => FoxEntryPresentation.ConnectedWarp,
                "fox-direct" => FoxEntryPresentation.ConnectedDirect,
                _ => FoxEntryPresentation.Idle,
            };
            var warpView = (ready && warpAvailable, warpEnabled, warpState);
            if (renderedWarp != warpView) {
                renderedWarp = warpView;
                warpHost.IsVisible = warpView.Item1;
                warpHost.Content = FoxAutomaticWarpCard.Build(warpView.Item1, warpEnabled, warpState, enabled => {
                    if (FoxAutomaticWindowsWarpActivation.SetOptIn(enabled)) warpEnabled = enabled;
                    renderedWarp = null;
                    // Do not replace the Switch while its event is still being dispatched.
                    Avalonia.Threading.Dispatcher.UIThread.Post(Render);
                });
            }
            warpHost.IsEnabled = !connectPending;
            warpPreparation.IsVisible = ready && canPrepareWarp;
            warpPrepare.IsEnabled = !busy && !connectPending && !CoreManager.Instance.IsRunning;
            refresh.IsEnabled = !busy && ready;
            remove.IsEnabled = !busy && account is not null;
            accounts.IsEnabled = country.IsEnabled = add.IsEnabled = back.IsEnabled = !busy;
        }
        var cts = new CancellationTokenSource(); Closed += (_, _) => cts.Cancel();
        async Task CheckWarpAvailabilityAsync(bool reset = false) {
            var generation = ++warpCheckGeneration;
            if (reset) { warpAvailable = false; canPrepareWarp = false; Render(); }
            var selectedCountry = country.SelectedItem as string ?? "REC";
            var bindInterface = AppManager.Instance.Config.CoreBasicItem.BindInterface;
            var check = await Task.Run(() => (
                Available: FoxAutomaticWindowsWarpActivation.IsAvailable(selectedCountry, bindInterface),
                CanPrepare: FoxAutomaticWindowsWarpActivation.CanPrepareIdentity()));
            if (cts.IsCancellationRequested || generation != warpCheckGeneration) return;
            warpAvailable = check.Available;
            canPrepareWarp = check.CanPrepare;
            Render();
        }
        async Task Load(string? id = null) {
            List<FoxAccount> saved;
            try
            {
                saved = await FoxAccounts.ListAsync();
                vaultUnreadable = repairConfirmed = false;
            }
            catch (FoxException e) when (e.Code == "vault_unreadable")
            {
                vaultUnreadable = true;
                accounts.ItemsSource = Array.Empty<FoxAccount>();
                status.Text = FoxUi.Error(e);
                tabs.SelectedIndex = 1;
                Render();
                return;
            }
            accounts.ItemsSource = saved;
            var activeId = CoreManager.Instance.ActiveFoxAccountId;
            accounts.SelectedItem = saved.FirstOrDefault(a => a.Id == id)
                ?? saved.FirstOrDefault(a => a.Id == activeId) ?? saved.FirstOrDefault();
            Render();
        }
        void Selection() { if (accounts.SelectedItem is FoxAccount account) {
            quota.Text = FoxUi.Quota(account); country.SelectedItem = account.Country;
            var allowance = FoxQuota.From(FoxUi.QuotaNumber(account, "quota_max"), FoxUi.QuotaNumber(account, "quota_remaining"));
            quotaBar.IsVisible = allowance.HasValue; quotaBar.Value = allowance?.Fraction ?? 0;
            quotaBar.Foreground = new SolidColorBrush(Color.Parse(allowance?.Fraction >= 0.9 ? "#D95D64" : "#C77739"));
            Avalonia.Automation.AutomationProperties.SetName(quotaBar, quota.Text);
        } Render(); }
        accounts.SelectionChanged += (_, _) => { adding = false; Selection(); };
        add.Click += (_, _) => { adding = true; status.Text = ""; Render(); };
        back.Click += (_, _) => { adding = false; Render(); };
        async Task Run(Func<Task> work) {
            if (busy) return; busy = true; Render();
            status.Text = FoxUi.T("در حال ارتباط امن با سرویس…", "Contacting the provider securely…");
            try { await work(); } catch (OperationCanceledException) { status.Text = FoxUi.T("لغو شد", "Cancelled"); }
            catch (Exception error) { status.Text = FoxUi.Error(error); await Load((accounts.SelectedItem as FoxAccount)?.Id); }
            finally { busy = false; Render(); }
        }
        country.SelectionChanged += (_, _) => _ = CheckWarpAvailabilityAsync(reset: true);
        country.SelectionChanged += async (_, _) => {
            if (busy || connectPending || accounts.SelectedItem is not FoxAccount account || account.Pending
                || country.SelectedItem is not string chosen || chosen == account.Country) return;
            var reconnectActive = CurrentFoxConnected() && CoreManager.Instance.ActiveFoxAccountId == account.Id;
            await Run(async () => {
                account.Country = chosen; await FoxAccounts.SaveAsync(account); await FoxProfiles.SyncAsync(account);
                await main.ProfilesViewModel.RefreshSubscriptions(); await main.ProfilesViewModel.RefreshServersBiz();
                if (reconnectActive)
                {
                    var requestVersion = main.ProfilesViewModel.ConnectionRequestVersion;
                    var sub = (await AppManager.Instance.SubItems()).First(s => s.Url == "dicode-fox://" + account.Id);
                    var node = (await AppManager.Instance.ProfileItems(sub.Id)).Single();
                    await main.ConnectPoolProfileAsync(node.IndexId, cts.Token, requestVersion);
                    status.Text = CoreManager.Instance.IsRunning
                        ? FoxUi.T("موقعیت جدید روباه ذخیره و متصل شد.", "New Fox location saved and reconnected.")
                        : FoxUi.T("اتصال به موقعیت جدید برقرار نشد؛ گزارش را بررسی کنید.", "Reconnect to the new location failed; check the log.");
                }
                else
                {
                    status.Text = FoxUi.T("کشور برای اتصال بعدی ذخیره شد؛ از فهرست سرورها هم می‌توانید وصل شوید.", "Location saved for your next connection. You can also connect from the server list.");
                }
            });
        };
        async Task RefreshViews() { await main.ProfilesViewModel.RefreshSubscriptions(); await main.ProfilesViewModel.RefreshServersBiz(); }
        repair.Click += (_, _) => { repairConfirmed = true; Render(); };
        cancelRepair.Click += (_, _) => { repairConfirmed = false; Render(); };
        confirmRepair.Click += async (_, _) => await Run(async () =>
        {
            if (!vaultUnreadable || !repairConfirmed) return;
            var backup = await FoxAccounts.ArchiveUnreadableVaultAsync();
            await Load();
            if (backup is not null)
                status.Text = FoxUi.T("نسخهٔ پشتیبان محفوظ است. حالا دوباره با موزیلا وارد شوید.", "The backup was kept. You can now sign in on Mozilla’s page again.");
        });
        async Task SignIn() { await Run(async () => {
            var account = await new FoxBrowserWindow().ShowDialog<FoxAccount?>(this);
            if (account is null)
            {
                await Load((accounts.SelectedItem as FoxAccount)?.Id);
                if (!vaultUnreadable) status.Text = FoxUi.T("لغو شد", "Cancelled");
                return;
            }
            adding = false; await Load(account.Id); await RefreshViews(); tabs.SelectedIndex = 0;
            status.Text = FoxUi.T("حساب تأیید شد؛ برای اتصال دکمهٔ بالای صفحه را بزنید.", "Account verified. Use the connect button at the top.");
        }); }
        browserLogin.Click += async (_, _) => await SignIn();
        reauthenticate.Click += async (_, _) => await SignIn();
        refresh.Click += async (_, _) => await Run(async () => {
            if (accounts.SelectedItem is not FoxAccount account) return;
            account.Country = country.SelectedItem?.ToString() ?? "REC"; await FoxAccounts.SaveAsync(account);
            await FoxAccounts.RefreshAsync(account.Id, true, cts.Token); await Load(account.Id); await RefreshViews(); status.Text = FoxUi.T("سهمیه و ساب تازه شدند؛ یک سرور برای این حساب باقی می‌ماند.", "Allowance and subscription refreshed; this account retains one profile.");
        });
        warpPrepare.Click += async (_, _) => await Run(async () => {
            if (connectPending || CoreManager.Instance.IsRunning) return;
            var prepared = await CoreManager.Instance.PrepareFoxWarpIdentityAsync(cts.Token);
            await CheckWarpAvailabilityAsync(reset: true);
            status.Text = prepared
                ? FoxUi.T("وارپ آماده شد. حالا می‌توانید وارپ خودکار را روشن کنید.", "WARP is prepared. You can now turn on automatic WARP.")
                : FoxUi.T("وارپ آماده نشد. وی‌پی‌ان را قطع کنید و دوباره امتحان کنید.", "WARP could not be prepared. Disconnect any VPN and try again.");
        });
        connect.Click += async (_, _) => {
            if (connectPending || CurrentFoxConnected()) {
                if (main.ProfilesViewModel.StopConnection is { } stop) await stop();
                connectPending = false; Render(); return;
            }
            connectPending = true; Render();
            try { await Run(async () => {
            var requestVersion = main.ProfilesViewModel.ConnectionRequestVersion;
            if (accounts.SelectedItem is not FoxAccount account || account.Pending) throw new FoxException("login_required", "Complete account sign-in first");
            account.Country = country.SelectedItem?.ToString() ?? "REC"; await FoxAccounts.SaveAsync(account); await FoxProfiles.SyncAsync(account); await RefreshViews();
            var sub = (await AppManager.Instance.SubItems()).First(s => s.Url == "dicode-fox://" + account.Id); var node = (await AppManager.Instance.ProfileItems(sub.Id)).Single();
            await main.ConnectPoolProfileAsync(node.IndexId, cts.Token, requestVersion);
            status.Text = CoreManager.Instance.IsRunning ? FoxUi.T("روباه فعال شد؛ جزئیات و ترافیک در خانه دیده می‌شوند.", "Fox is active; connection details and traffic are shown on Home.") : FoxUi.T("اتصال برقرار نشد؛ گزارش را بررسی کنید.", "Connection did not start; check the log.");
            }); } finally { connectPending = false; Render(); }
        };
        copyProxy.Click += async (_, _) => await Run(async () => {
            if (Clipboard is { } clipboard) await clipboard.SetTextAsync(FoxProfiles.ShareUri);
            status.Text = FoxUi.T("لینک کپی شد؛ هنگام اتصال روباه، پروکسی محلی فعال است.", "Link copied; the local proxy is active while Fox is connected.");
        });
        remove.Click += async (_, _) => await Run(async () => {
            if (accounts.SelectedItem is not FoxAccount account) return;
            var selected = await AppManager.Instance.GetProfileItem(AppManager.Instance.Config.IndexId);
            if (FoxProfiles.Read(selected)?.AccountId == account.Id && main.ProfilesViewModel.StopConnection is { } stop) await stop();
            await FoxAccounts.RemoveAsync(account.Id); await Load(); await RefreshViews(); status.Text = FoxUi.T("حساب فقط از این برنامه حذف شد.", "Account removed from this application only.");
        });
        Opened += async (_, _) => {
            try {
                await Load();
                if (vaultUnreadable) return;
                var cached = FoxLocationCache.Read();
                if (cached.Length > 0) country.ItemsSource = cached;
                var locations = await FoxAccounts.RequestAsync(new JsonObject { ["operation"] = "locations" }, cts.Token);
                FoxAutomaticWindowsWarpActivation.RememberTrustedLocations(locations);
                var values = new[] { "REC" }.Concat((locations["locations"] as JsonArray ?? []).Select(l => l?["country_code"]?.ToString() ?? "").Where(x => x.Length == 2).Distinct()).ToArray();
                FoxLocationCache.Write(values); country.ItemsSource = values.OrderBy(v => v == "REC" ? "" : FoxUi.CountryLabel(v)).ToArray(); country.SelectedItem = (accounts.SelectedItem as FoxAccount)?.Country ?? "REC";
                await CheckWarpAvailabilityAsync(reset: true);
            } catch (Exception e) { status.Text = FoxUi.Error(e); }
        };
        var connectionTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        connectionTimer.Tick += (_, _) => Render();
        var warpRefreshTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        warpRefreshTimer.Tick += (_, _) => _ = CheckWarpAvailabilityAsync();
        Opened += (_, _) => { connectionTimer.Start(); warpRefreshTimer.Start(); };
        Closed += (_, _) => { connectionTimer.Stop(); warpRefreshTimer.Stop(); };
        Render();
        ScrollViewer TabContent(params Control[] controls)
        {
            var panel = new StackPanel { Margin = new Thickness(18, 12), Spacing = 13 };
            foreach (var control in controls) panel.Children.Add(control);
            return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = panel };
        }
        TextBlock TabHeader(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 210 };
        tabs.ItemsSource = new[] {
            new TabItem {
                Header = TabHeader(FoxUi.T("اتصال و موقعیت", "Connection & location")),
                Content = TabContent(accountPrompt, connect, connectionPanel, warpPreparation, warpHost, allowancePanel, tutorial, new SponsorBanner { Placement = "fox" },
                    new TextBlock { Text = FoxUi.T("TCP و DNS رمزگذاری‌شده پشتیبانی می‌شوند؛ UDP عمومی پشتیبانی نمی‌شود.", "Supports TCP and encrypted DNS, not arbitrary UDP."), TextWrapping = TextWrapping.Wrap })
            },
            new TabItem {
                Header = TabHeader(FoxUi.T("حساب‌های شما", "Your accounts")),
                Content = TabContent(repairPanel,
                    new TextBlock { Text = FoxUi.T("حساب فعال", "Current account"), FontWeight = FontWeight.SemiBold }, accounts, add, back, steps, credentialsPanel, verificationPanel, accountActions,
                    new TextBlock { Text = FoxUi.T("اتصال غیررسمی Firefox VPN با حساب شما. سهمیه و موقعیت‌های مجاز را Mozilla تعیین می‌کند؛ رمز عبور ذخیره نمی‌شود.", "Unofficial Firefox VPN connection using your account. Mozilla controls eligibility, locations and allowance. Passwords are never stored."), TextWrapping = TextWrapping.Wrap })
            },
        };
        tabs.SelectedIndex = 0;
        var layout = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(new TextBlock { Text = FoxUi.T("روباه", "Fox"), FontSize = 28, FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 4, 6, 8) });
        Grid.SetRow(tabs, 1); layout.Children.Add(tabs);
        status.Margin = new Thickness(6, 4); Grid.SetRow(status, 2); layout.Children.Add(status);
        Content = layout;
    }
}

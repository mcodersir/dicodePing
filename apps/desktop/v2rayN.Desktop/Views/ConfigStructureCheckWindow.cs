using Avalonia.Automation;
using Avalonia.Layout;
using ServiceLib.Services;
using static ServiceLib.Services.OfflineConfigStructureCheck;
using StructureResult = ServiceLib.Services.OfflineConfigStructureCheck.Result;

namespace v2rayN.Desktop.Views;

internal sealed class ConfigStructureCheckWindow : Window
{
    internal ConfigStructureCheckWindow()
    {
        Name = "configStructureWindow";
        Title = FoxUi.T("بررسی ساختار JSON", "JSON structure check");
        Width = 560;
        Height = 530;
        MinWidth = 315;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FoxUi.T("fa", "en") == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        var explanation = new TextBlock
        {
            Name = "configStructureScope",
            Text = FoxUi.T(
                "فقط ساختار JSON، تا ۲۵۶ کیبی‌بایت و ۳۲ سطح، بررسی می‌شود. این بررسی سازگاری اجرایی هسته یا اتصال را تأیید نمی‌کند. متن ذخیره، ارسال یا وارد نمی‌شود.",
                "Checks JSON structure only, up to 256 KiB and 32 levels. It does not validate engine behavior or connectivity. Text is not saved, sent, or imported."),
            TextWrapping = TextWrapping.Wrap,
        };
        var coreLabel = FoxUi.T("هسته را انتخاب کنید", "Choose the core");
        var core = new ComboBox
        {
            Name = "configStructureCore",
            ItemsSource = new[] { "Xray", "sing-box" },
            PlaceholderText = coreLabel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = -1,
        };
        AutomationProperties.SetName(core, coreLabel);
        var pasteLabel = FoxUi.T("متن کانفیگ JSON را اینجا جای‌گذاری کنید", "Paste JSON configuration text here");
        var input = new TextBox
        {
            Name = "configStructureInput",
            PlaceholderText = pasteLabel,
            AcceptsReturn = true,
            IsUndoEnabled = false,
            MinHeight = 155,
            MaxHeight = 230,
            // One extra code unit ensures oversized ASCII pastes are not truncated into allowed input.
            MaxLength = MaxUtf8Bytes + 1,
            TextWrapping = TextWrapping.Wrap,
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetName(input, pasteLabel);

        var check = ActionButton("configStructureCheck", "بررسی ساختار", "Check structure");
        var clear = ActionButton("configStructureClear", "پاک کردن متن", "Clear text");
        var close = ActionButton("configStructureClose", "بستن", "Close");
        var result = new TextBlock { Name = "configStructureResult", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        var body = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                explanation, core, input,
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { check, clear, close } },
                result,
            },
        };
        Content = new ScrollViewer
        {
            Margin = new Thickness(12),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border { Classes = { "DicodeCard" }, Padding = new Thickness(12), Child = body },
        };

        bool working = false, closed = false;
        var modules = DesktopModuleManager.Instance;
        CancellationTokenSource? activeCheck = null;
        var available = modules.CanCheckConfigStructure;
        var unavailable = FoxUi.T("بررسی ساختار اکنون در دسترس نیست.", "The structure check is currently unavailable.");
        int revision = 0;
        Core? ReadCore() => core.SelectedIndex switch { 0 => Core.Xray, 1 => Core.SingBox, _ => null };
        void Update()
        {
            check.IsEnabled = available && !working && !closed && ReadCore().HasValue && !string.IsNullOrEmpty(input.Text);
            clear.IsEnabled = !string.IsNullOrEmpty(input.Text);
        }
        void Changed()
        {
            revision++;
            activeCheck?.Cancel();
            result.Text = available ? null : unavailable;
            Update();
        }
        core.SelectionChanged += (_, _) => Changed();
        input.TextChanged += (_, _) => Changed();
        clear.Click += (_, _) => input.Text = null;
        close.Click += (_, _) => Close();
        check.Click += async (_, _) =>
        {
            if (!check.IsEnabled || ReadCore() is not { } selected || input.Text is not { Length: > 0 } source) return;
            var run = revision;
            using var cancel = new CancellationTokenSource();
            activeCheck = cancel;
            working = true;
            Update();
            try
            {
                var outcome = await modules.CheckConfigStructureAsync(source, selected, cancel.Token);
                if (!closed && run == revision && !cancel.IsCancellationRequested)
                    result.Text = outcome is { } verdict ? Caption(verdict) : unavailable;
            }
            finally
            {
                activeCheck = null;
                working = false;
                Update();
            }
        };
        Opened += (_, _) => core.Focus();
        Closed += (_, _) =>
        {
            closed = true;
            activeCheck?.Cancel();
            input.Text = null;
            result.Text = null;
        };
        if (!available) result.Text = unavailable;
        Update();
    }

    private static Button ActionButton(string name, string fa, string en)
    {
        var label = FoxUi.T(fa, en);
        var button = new Button { Name = name, Content = label, Margin = new Thickness(0, 0, 6, 4) };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static string Caption(StructureResult outcome) => outcome switch
    {
        StructureResult.StructureMatched => FoxUi.T("ساختار پایه با هستهٔ انتخاب‌شده مطابقت دارد. اجرا یا اتصال بررسی نشد.",
            "Basic structure matches the selected core. Engine behavior and connectivity were not tested."),
        StructureResult.CoreRequired => FoxUi.T("ابتدا هسته را انتخاب کنید.", "Choose a core first."),
        StructureResult.TooLarge => FoxUi.T("اندازهٔ متن بیش از ۲۵۶ کیبی‌بایت است.", "The text exceeds 256 KiB."),
        StructureResult.DuplicateProperty => FoxUi.T("در یکی از شیءهای JSON نام کلید تکراری وجود دارد.", "A JSON object contains a duplicate property name."),
        StructureResult.TopLevelObjectRequired => FoxUi.T("سطح اول JSON باید یک شیء باشد.", "The JSON root must be an object."),
        StructureResult.NonemptyOutboundsRequired => FoxUi.T("بخش outbounds باید آرایه‌ای غیرخالی باشد.", "outbounds must be a nonempty array."),
        StructureResult.InboundsArrayRequired => FoxUi.T("اگر inbounds وجود دارد، باید آرایه باشد.", "If present, inbounds must be an array."),
        StructureResult.WrongCore => FoxUi.T("یکی از ورودی‌ها یا خروجی‌ها کلید هستهٔ دیگری را دارد.", "An inbound or outbound uses the other core’s discriminator."),
        StructureResult.InvalidEntry => FoxUi.T("ساختار یکی از ورودی‌ها یا خروجی‌ها با هستهٔ انتخاب‌شده سازگار نیست.",
            "An inbound or outbound does not match the selected core’s basic structure."),
        StructureResult.DuplicateTag => FoxUi.T("در همان بخش ورودی یا خروجی، یک برچسب تکراری است.", "An inbound or outbound tag is duplicated within its direction."),
        _ => FoxUi.T("متن JSON معتبر نیست یا بیش از ۳۲ سطح تو‌در‌تو است.", "The text is not strict JSON or exceeds 32 levels."),
    };
}

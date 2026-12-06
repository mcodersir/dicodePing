using Avalonia.Automation;
using Avalonia.Layout;

namespace v2rayN.Desktop.Views;

public enum FoxEntryPresentation
{
    Idle, TryingDirect, TryingWarp, ConnectedWarp, ConnectedDirect, WarpFailed
}

public static class FoxAutomaticWarpCard
{
    // Supply available only for a verified installed transport, not from the saved option.
    // The preference changes future attempts; route status is always read from the connection.
    public static Control Build(bool available, bool enabled, FoxEntryPresentation state, Action<bool> setForNextConnection)
    {
        if (!available) return new Border { IsVisible = false };
        var title = FoxUi.T("وارپ خودکار", "Automatic WARP");
        var toggle = new ToggleSwitch
        {
            Name = "FoxAutomaticWarpToggle", IsChecked = enabled,
            OnContent = FoxUi.T("روشن", "On"), OffContent = FoxUi.T("خاموش", "Off"),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44,
        };
        AutomationProperties.SetName(toggle, title);
        toggle.IsCheckedChanged += (_, _) => setForNextConnection(toggle.IsChecked == true);
        var status = state switch
        {
            FoxEntryPresentation.TryingDirect => FoxUi.T("در حال تلاش مستقیم روباه…", "Trying Fox directly…"),
            FoxEntryPresentation.TryingWarp => FoxUi.T("مهلت اتصال تمام شد؛ تلاش از مسیر وارپ…", "Network timed out. Trying Fox via WARP…"),
            FoxEntryPresentation.ConnectedWarp => FoxUi.T("متصل از مسیر وارپ · خروجی روباه", "Connected via WARP · Fox exit"),
            FoxEntryPresentation.ConnectedDirect => FoxUi.T("متصل مستقیم · خروجی روباه", "Connected directly · Fox exit"),
            FoxEntryPresentation.WarpFailed => FoxUi.T("اتصال از مسیر وارپ برقرار نشد.", "Could not connect via WARP."),
            _ => "",
        };
        return new Border
        {
            Name = "FoxAutomaticWarpCard", Classes = { "DicodeCard" }, Padding = new Thickness(14),
            Child = new StackPanel
            {
                Spacing = 8, Children =
                {
                    new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    toggle,
                    new TextBlock
                    {
                        Text = FoxUi.T(
                            "روباه اول مستقیم وصل می‌شود. اگر مهلت اتصال به پایان برسد، یک بار از مسیر وارپ امتحان می‌کند. خروجی همچنان روباه است.",
                            "Fox tries its normal connection first. After a network timeout, it tries WARP once as the entry route. Your exit is still Fox."),
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock { Name = "FoxAutomaticWarpStatus", Text = status, TextWrapping = TextWrapping.Wrap, IsVisible = status.Length != 0 },
                },
            },
        };
    }
}

using Avalonia.Layout;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public sealed class GlassAppearanceOptions : UserControl
{
    public GlassAppearanceOptions()
    {
        var picker = new ComboBox
        {
            Name = "DicodeGlassScenePicker", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44,
        };
        Avalonia.Automation.AutomationProperties.SetName(picker, ResUI.DicodeInterfaceStyle);
        GlassAppearance.UseScenes(picker);
        var synchronizing = false;
        void Refresh()
        {
            synchronizing = true;
            picker.SelectedValue = ThemeSettingViewModel.ReadScene();
            synchronizing = false;
        }
        AttachedToVisualTree += (_, _) => Refresh();
        picker.DropDownOpened += (_, _) => Refresh();
        picker.SelectionChanged += async (_, _) =>
        {
            if (synchronizing || picker.SelectedValue is not string selected || selected == ThemeSettingViewModel.ReadScene()) return;
            picker.IsEnabled = false;
            try
            {
                await ThemeSettingViewModel.SetSceneAsync(selected);
                Refresh();
            }
            finally { picker.IsEnabled = true; }
        };
        var card = new Border
        {
            MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(20), Margin = new Thickness(8),
            Child = new StackPanel { Spacing = 12, Children =
            {
                new TextBlock { Text = ResUI.DicodeInterfaceStyle, FontWeight = FontWeight.SemiBold, FontSize = 19 },
                new TextBlock { Text = FoxUi.T("سبک شیشهٔ مایع را انتخاب کنید. پیش‌فرض دستگاه با حالت روشن و تیرهٔ سیستم هماهنگ می‌شود.",
                    "Choose a Liquid Glass scene. System default follows your device’s light or dark mode."), TextWrapping = TextWrapping.Wrap },
                picker,
            } },
        };
        card.Classes.Add("DicodeCard");
        Content = new ScrollViewer { Content = card };
    }
}

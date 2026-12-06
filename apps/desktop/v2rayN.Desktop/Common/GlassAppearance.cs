using Avalonia.Data;
using v2rayN.Desktop.Views;

namespace v2rayN.Desktop.Common;

internal static class GlassAppearance
{
    // Keep reading any existing configuration, but render Glass even if an old
    // installation still stores "classic". The next settings save writes the new value.
    internal static bool IsEnabled => true;

    internal sealed record Scene(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    internal static IReadOnlyList<Scene> Scenes() =>
    [
        new(nameof(ETheme.FollowSystem), FoxUi.T("پیش‌فرض دستگاه", "System default")),
        new(nameof(ETheme.Light), FoxUi.T("روشن", "Light")),
        new(nameof(ETheme.Dark), FoxUi.T("تیرهٔ ثابت", "Always dark")),
        new(nameof(ETheme.Aquatic), FoxUi.T("آبی دریایی", "Aquatic")),
        new(nameof(ETheme.Desert), FoxUi.T("کویر", "Desert")),
        new(nameof(ETheme.Dusk), FoxUi.T("گرگ‌ومیش", "Dusk")),
        new(nameof(ETheme.NightSky), FoxUi.T("آسمان شب", "Night sky")),
    ];

    internal static void UseScenes(ComboBox picker)
    {
        picker.ItemsSource = Scenes();
        picker.SelectedValueBinding = new ReflectionBinding(nameof(Scene.Key));
    }
}

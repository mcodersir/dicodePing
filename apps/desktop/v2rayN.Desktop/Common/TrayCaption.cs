namespace v2rayN.Desktop.Common;

/// <summary>Relocalizes existing native menu items without recreating icons or touching their commands.</summary>
public sealed class TrayCaption : AvaloniaObject
{
    private TrayCaption() { }

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<TrayCaption, NativeMenuItem, string?>("Key");

    public static string? GetKey(NativeMenuItem item) => item.GetValue(KeyProperty);
    public static void SetKey(NativeMenuItem item, string? value) => item.SetValue(KeyProperty, value);

    internal static void Refresh(Application app, CultureInfo culture)
    {
        if (TrayIcon.GetIcons(app) is not { } icons)
            return;
        foreach (var icon in icons)
            UpdateMenu(icon.Menu, culture);
    }

    private static void UpdateMenu(NativeMenu? menu, CultureInfo culture)
    {
        if (menu is null)
            return;
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
        {
            if (GetKey(item) is { } key && ResUI.ResourceManager.GetString(key, culture) is { } localized
                && !Equals(item.Header, localized))
                item.Header = localized;
            UpdateMenu(item.Menu, culture);
        }
    }
}

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Reflection;

internal static class DesktopConfigStructureSmoke
{
    internal static void Verify(Window owner, Button entry, TextBox search, MethodInfo language, Action<Func<bool>> wait)
    {
        foreach (var fa in new[] { true, false })
        {
            language.Invoke(null, [fa ? "fa" : "en"]);
            var query = fa ? "ساختار کانفیگ" : "JSON configuration";
            var caption = fa ? "باز کردن بررسی ساختار JSON" : "Open JSON structure check";
            search.Text = query;
            wait(() => entry.IsEffectivelyVisible && AutomationProperties.GetName(entry) == caption);
            if (!entry.Focusable || entry.Content is not TextBlock label || label.Text != caption)
                throw new Exception("Structure validation is not discoverable and keyboard-accessible.");

            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => owner.OwnedWindows.Any(view => view.Name == "configStructureWindow"));
            var dialog = owner.OwnedWindows.Single(view => view.Name == "configStructureWindow");
            T Find<T>(string name) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            var input = Find<TextBox>("configStructureInput");
            var core = Find<ComboBox>("configStructureCore");
            var check = Find<Button>("configStructureCheck");
            var status = Find<TextBlock>("configStructureResult");
            if (core.SelectedIndex != -1 || input.IsUndoEnabled || check.IsEnabled || !input.Focusable)
                throw new Exception("The offline check must wait for input and explicit core selection.");
            input.Text = """{"outbounds":[{"protocol":"freedom"}]}""";
            wait(() => !check.IsEnabled);
            core.SelectedIndex = 0;
            wait(() => check.IsEnabled);
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var matched = fa ? "ساختار پایه با هستهٔ انتخاب‌شده مطابقت دارد." : "Basic structure matches the selected core.";
            wait(() => status.Text?.StartsWith(matched, StringComparison.Ordinal) == true);
            core.SelectedIndex = 1;
            wait(() => check.IsEnabled && string.IsNullOrEmpty(status.Text));
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var wrong = fa ? "یکی از ورودی‌ها یا خروجی‌ها کلید هستهٔ دیگری را دارد." : "An inbound or outbound uses the other core’s discriminator.";
            wait(() => status.Text == wrong);
            Find<Button>("configStructureClear").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => !check.IsEnabled && string.IsNullOrEmpty(input.Text) && string.IsNullOrEmpty(status.Text));
            Find<Button>("configStructureClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => entry.IsEnabled && !owner.OwnedWindows.Contains(dialog));
        }
        search.Text = "";
        Console.WriteLine("PASS offline JSON structure UI: EN/FA searchable keyboard entry, explicit core, correct result, and clear");
    }
}

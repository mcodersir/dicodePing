using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using ServiceLib.Handler;
using ServiceLib.Manager;
using System.Reflection;

internal static class DesktopManagedFilterExceptionsSmoke
{
    internal static void Verify(Window owner, Button entry, TextBox search, MethodInfo language, Action<Func<bool>> wait)
    {
        foreach (var (fa, stale) in new[] { (true, true), (true, false), (false, false) })
        {
            var baseline = fa ? 0 : 32;
            var expected = fa ? 32 : 0;
            language.Invoke(null, [fa ? "fa" : "en"]);
            search.Text = fa ? "استثناهای مسدودسازی" : "filter exceptions";
            var caption = fa ? "مدیریت استثناهای مسدودسازی" : "Manage filter exceptions";
            wait(() => entry.IsEffectivelyVisible && AutomationProperties.GetName(entry) == caption);
            if (!entry.Focusable || entry.Content?.ToString() != caption)
                throw new Exception("Managed filter exceptions are not discoverable and keyboard-accessible.");
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => owner.OwnedWindows.Any(view => view.Name == "managedFilterExceptionsWindow"));
            var dialog = owner.OwnedWindows.Single(view => view.Name == "managedFilterExceptionsWindow");
            T Find<T>(string name) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            var family = Find<CheckBox>("filterFamily32");
            var review = Find<Button>("moduleExceptionsReview");
            var save = Find<Button>("moduleExceptionsSave");
            var status = Find<TextBlock>("moduleExceptionsSummary");
            if (dialog.FlowDirection != (fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight) ||
                !family.IsEnabled || !family.Focusable || family.FlowDirection != FlowDirection.LeftToRight ||
                AutomationProperties.GetName(family) != "doubleclick.net" ||
                review.IsEnabled || save.IsEnabled || dialog.GetVisualDescendants().OfType<CheckBox>().Count() != 14)
                throw new Exception("Exception editor lacks the fixed accessible family choices or requires no review.");
            if (fa) family.IsChecked = true;
            else Find<Button>("moduleExceptionsClear").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!review.IsEnabled || save.IsEnabled || AppManager.Instance.Config.GuiItem.ManagedFilterExceptionMask != baseline)
                throw new Exception("An unreviewed exception changed the real saved preference.");
            review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => save.IsEnabled && status.Text?.Contains("doubleclick.net", StringComparison.Ordinal) == true);
            if (stale)
            {
                var config = AppManager.Instance.Config;
                var selected = config.IndexId;
                config.IndexId = "owned-test-profile-not-selected-before";
                config.IndexId = selected;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                wait(() => status.Text?.StartsWith("ذخیره نشد.", StringComparison.Ordinal) == true);
                if (ConfigHandler.LoadConfig()?.GuiItem.ManagedFilterExceptionMask != baseline ||
                    config.GuiItem.ManagedFilterExceptionMask != baseline || CoreManager.Instance.IsRunning)
                    throw new Exception("Stale reviewed selection changed filter preferences or launched a core.");
                Find<Button>("moduleExceptionsClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                wait(() => entry.IsEnabled && !owner.OwnedWindows.Contains(dialog));
                continue;
            }
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var completed = fa ? "ذخیره شد. اتصال فعلی تغییری نکرد." : "Saved. The current connection was not changed.";
            wait(() => status.Text == completed);
            if (ConfigHandler.LoadConfig()?.GuiItem.ManagedFilterExceptionMask != expected ||
                AppManager.Instance.Config.GuiItem.ManagedFilterExceptionMask != expected || CoreManager.Instance.IsRunning)
                throw new Exception("Exception save/clear did not persist correctly or unexpectedly started a core.");
            Find<Button>("moduleExceptionsClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            wait(() => entry.IsEnabled && !owner.OwnedWindows.Contains(dialog));
        }

        search.Text = "";
        Console.WriteLine("PASS managed filter exceptions UI: 14 bounded families, EN/FA keyboard entry, explicit review, stale ABA rejected, fresh persist and clear, no core launch");
    }
}

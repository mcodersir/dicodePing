using Avalonia.Automation;
using Avalonia.Layout;
using ServiceLib.Services.CoreConfig;

namespace v2rayN.Desktop.Views;

internal sealed class ManagedFilterExceptionsWindow : Window
{
    internal ManagedFilterExceptionsWindow(int baseline, string? adsUnavailable, string? trackersUnavailable,
        Func<int, CancellationToken, Task<bool>> commit)
    {
        Name = "managedFilterExceptionsWindow";
        Title = FoxUi.T("استثناهای تبلیغات و ردیاب‌ها", "Ad and tracker exceptions");
        Width = 560; Height = 620; MinWidth = 315; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FoxUi.T("fa", "en") == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(Label(
            "برای استثنا کردن یک دامنه و همهٔ زیردامنه‌هایش، تیک آن را بزنید. فقط فهرست داخلی این دو ماژول تغییر می‌کند؛ فیلترهای دیگر و مسیر عادی همچنان اعمال می‌شوند. مسدودسازی تبلیغات داخل ویدیو تضمین نمی‌شود. نتیجه در اتصال سازگار بعدی اعمال می‌شود.",
            "Check a family to exclude that domain and all its subdomains. Only these built-in lists change; other filters and normal routing still apply. In-video ad blocking is not guaranteed. Changes take effect on the next compatible connection."));
        var rows = new List<(ManagedFilterFamily Family, CheckBox Box, bool Unavailable)>();
        foreach (var tracking in new[] { false, true })
        {
            var heading = tracking ? Label("ردیاب‌ها", "Trackers") : Label("تبلیغات", "Advertising");
            heading.FontWeight = FontWeight.SemiBold;
            AutomationProperties.SetHeadingLevel(heading, 2);
            body.Children.Add(heading);
            var reason = tracking ? trackersUnavailable : adsUnavailable;
            if (reason is not null) body.Children.Add(new TextBlock { Text = reason, TextWrapping = TextWrapping.Wrap });
            foreach (var family in ManagedFilterExceptions.Families.Where(family => family.Tracking == tracking))
            {
                var box = new CheckBox
                {
                    Name = $"filterFamily{family.Mask}", Content = family.Domain,
                    FlowDirection = FlowDirection.LeftToRight, IsChecked = (baseline & family.Mask) != 0,
                    IsEnabled = reason is null,
                };
                AutomationProperties.SetName(box, family.Domain);
                rows.Add((family, box, reason is not null));
                body.Children.Add(box);
            }
        }

        var clear = Action("moduleExceptionsClear", "پاک کردن استثناهای قابل تغییر", "Clear editable exceptions");
        var review = Action("moduleExceptionsReview", "مرور تغییرات", "Review changes");
        var save = Action("moduleExceptionsSave", "ذخیرهٔ تغییرات مرورشده", "Save reviewed changes");
        var close = Action("moduleExceptionsClose", "بستن", "Close");
        var summary = new TextBlock { Name = "moduleExceptionsSummary", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        body.Children.Add(new WrapPanel { Children = { clear, review, save, close } });
        body.Children.Add(summary);
        Content = new ScrollViewer
        {
            Margin = new Thickness(12),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border { Classes = { "DicodeCard" }, Padding = new Thickness(12), Child = body },
        };

        // Keep cancellation alive after closing until any in-flight save has returned.
        var cancel = new CancellationTokenSource();
        int? reviewed = null;
        var busy = false;
        var closed = false;
        var completed = false;
        int Draft() => rows.Where(row => row.Box.IsChecked == true).Aggregate(0, (mask, row) => mask | row.Family.Mask);
        void Update()
        {
            foreach (var row in rows) row.Box.IsEnabled = !row.Unavailable && !busy && !completed;
            clear.IsEnabled = !busy && !completed && rows.Any(row => !row.Unavailable && row.Box.IsChecked == true);
            review.IsEnabled = !busy && !completed && Draft() != baseline;
            save.IsEnabled = !busy && !completed && reviewed == Draft() && Draft() != baseline;
        }
        foreach (var row in rows)
            row.Box.IsCheckedChanged += (_, _) => { reviewed = null; summary.Text = null; Update(); };
        clear.Click += (_, _) =>
        {
            foreach (var row in rows.Where(row => !row.Unavailable)) row.Box.IsChecked = false;
        };
        review.Click += (_, _) =>
        {
            var proposed = Draft();
            if (proposed == baseline || busy || completed) return;
            reviewed = proposed;
            summary.Text = FoxUi.T("تغییرهای مرورشده:", "Reviewed changes:") + "\n" +
                string.Join("\n", rows.Where(row => ((proposed ^ baseline) & row.Family.Mask) != 0)
                    .Select(row => ((proposed & row.Family.Mask) != 0
                        ? FoxUi.T("استثنا شود: ", "Exclude: ")
                        : FoxUi.T("به فهرست داخلی برگردد: ", "Return to built-in list: ")) + row.Family.Domain));
            Update();
        };
        save.Click += async (_, _) =>
        {
            if (busy || completed || reviewed is not int mask || mask != Draft() || mask == baseline) return;
            busy = true;
            Update();
            try
            {
                var saved = await commit(mask, cancel.Token);
                if (closed) return;
                completed = saved;
                reviewed = null;
                summary.Text = saved
                    ? FoxUi.T("ذخیره شد. اتصال فعلی تغییری نکرد.", "Saved. The current connection was not changed.")
                    : FoxUi.T("ذخیره نشد. پنجره را ببندید و مسیر و تنظیمات تازه را دوباره بررسی کنید.",
                        "Not saved. Close this window and review the current route and preferences again.");
            }
            finally
            {
                busy = false;
                if (closed) cancel.Dispose(); else Update();
            }
        };
        close.Click += (_, _) => Close();
        Closed += (_, _) =>
        {
            closed = true;
            cancel.Cancel();
            if (!busy) cancel.Dispose();
        };
        Update();
    }

    private static TextBlock Label(string fa, string en) => new() { Text = FoxUi.T(fa, en), TextWrapping = TextWrapping.Wrap };
    private static Button Action(string name, string fa, string en)
    {
        var caption = FoxUi.T(fa, en);
        var button = new Button { Name = name, Content = caption, Margin = new Thickness(2) };
        AutomationProperties.SetName(button, caption);
        return button;
    }
}

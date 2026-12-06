using ServiceLib.Services;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildModuleRecoveryCard(Action refreshModuleControls)
    {
        var service = DesktopModuleRecovery.Instance;
        var save = ControlButton("modulesCheckpointSave", "ذخیره یا جایگزینی نقطهٔ بازگشت", "Save or replace checkpoint");
        var review = ControlButton("modulesCheckpointPreview", "پیش‌نمایش نقطهٔ ذخیره‌شده", "Preview stored checkpoint");
        var apply = ControlButton("modulesCheckpointRestore", "تأیید و بازیابی تنظیمات", "Confirm restore settings");
        var rows = new StackPanel { Name = "modulesCheckpointRows", Spacing = 6 };
        var message = Text("", "");
        message.Name = "modulesCheckpointStatus";
        message.IsVisible = false;
        var pane = new StackPanel { Spacing = 6, Children = { save, review, rows, apply, message } };
        var card = Card("↶", "بازیابی تنظیمات ماژول‌ها", "Module settings recovery",
            "فقط انتخاب‌های چهار ماژول در یک نقطهٔ محلی ذخیره می‌شوند. حساب، مسیر و کانفیگ در آن نیست. بازیابی اتصال فعلی را دوباره برقرار نمی‌کند.",
            "One local checkpoint stores only four module choices. No account, route or configuration is included. Restoring will not restart the current connection.", pane);
        (DesktopModuleRecoveryPreview Plan, (string? Selected, bool Tun) Route,
            DesktopModulePreferenceVersion Baseline)? approved = null;
        CancellationTokenSource? active = null;
        apply.IsEnabled = false;
        DetachedFromVisualTree += (_, _) => active?.Cancel();

        static Button ControlButton(string name, string fa, string en)
        {
            var button = new Button
            {
                Name = name,
                Content = new TextBlock { Text = FoxUi.T(fa, en), TextWrapping = TextWrapping.Wrap },
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            };
            Avalonia.Automation.AutomationProperties.SetName(button, FoxUi.T(fa, en));
            return button;
        }

        bool IsApprovedCurrent() => approved is { } p && p.Route == SelectedRoute &&
            ReferenceEquals(p.Baseline, _config.GuiItem.ReadModulePreferences());

        void ResetPreview()
        {
            approved = null;
            rows.Children.Clear();
        }

        void SetButtons(bool busy)
        {
            save.IsEnabled = review.IsEnabled = !busy;
            apply.IsEnabled = !busy && IsApprovedCurrent();
        }

        static string Caption(DesktopModuleRecoveryStatus status) => status switch
        {
            DesktopModuleRecoveryStatus.Saved => FoxUi.T("نقطهٔ بازگشت ذخیره شد.", "Checkpoint saved."),
            DesktopModuleRecoveryStatus.Preview => FoxUi.T("تغییرات را ببینید و برای بازیابی تأیید کنید.", "Review the changes, then confirm restore."),
            DesktopModuleRecoveryStatus.Restored => FoxUi.T("انتخاب‌های ماژول بازیابی شدند؛ اتصال فعلی دوباره برقرار نشد.", "Module choices restored; the current connection did not restart."),
            DesktopModuleRecoveryStatus.Missing => FoxUi.T("هنوز نقطهٔ بازگشتی ذخیره نشده است.", "No checkpoint has been saved yet."),
            DesktopModuleRecoveryStatus.Stale => FoxUi.T("مسیر، تنظیمات یا نقطهٔ بازگشت تغییر کرد. دوباره پیش‌نمایش بگیرید.", "The route, preferences or checkpoint changed. Review a new preview."),
            DesktopModuleRecoveryStatus.Incompatible => FoxUi.T("همهٔ تغییرات با مسیر انتخابی سازگار نیستند. هیچ تنظیمی تغییر نکرد.", "Some changes are incompatible with the selected route. Nothing was changed."),
            DesktopModuleRecoveryStatus.NoChanges => FoxUi.T("نقطهٔ بازگشت با تنظیمات فعلی یکسان است.", "The checkpoint already matches your current settings."),
            _ => FoxUi.T("نقطهٔ بازگشت قابل استفاده نیست. اگر لازم است انتخاب‌های فعلی را دوباره ذخیره کنید.", "The checkpoint is unavailable or invalid. Save the current choices again if appropriate."),
        };

        async Task Perform(Func<CancellationToken, Task<DesktopModuleRecoveryStatus>> command)
        {
            if (_syncing || active is not null) return;
            _syncing = true;
            using var cancel = new CancellationTokenSource();
            active = cancel;
            SetButtons(true);
            refreshModuleControls();
            try
            {
                var status = await command(cancel.Token);
                if (!cancel.IsCancellationRequested)
                {
                    message.Text = Caption(status);
                    message.IsVisible = true;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or
                OperationCanceledException or TimeoutException)
            {
                ResetPreview();
                if (!cancel.IsCancellationRequested)
                {
                    message.Text = Caption(DesktopModuleRecoveryStatus.Unavailable);
                    message.IsVisible = true;
                }
            }
            finally
            {
                active = null;
                SyncControls();
                _syncing = false;
                refreshModuleControls();
                SetButtons(false);
            }
        }

        save.Click += async (_, _) => await Perform(async token =>
        {
            ResetPreview();
            return await service.SaveAsync(_config, _config.GuiItem.ReadModulePreferences(), token);
        });
        review.Click += async (_, _) => await Perform(async token =>
        {
            ResetPreview();
            var route = SelectedRoute;
            var baseline = _config.GuiItem.ReadModulePreferences();
            var capability = await ReadCapability(route).WaitAsync(TimeSpan.FromSeconds(4), token);
            var outcome = await service.PreviewAsync(_config, baseline, capability, token);
            if (route != SelectedRoute || !ReferenceEquals(baseline, _config.GuiItem.ReadModulePreferences()))
                return DesktopModuleRecoveryStatus.Stale;
            if (outcome.Preview is { } item)
            {
                RenderPreview(item, capability);
                if (outcome.Status == DesktopModuleRecoveryStatus.Preview)
                    approved = (item, route, baseline);
            }
            return outcome.Status;
        });
        apply.Click += async (_, _) => await Perform(async token =>
        {
            if (approved is not { } entry || !IsApprovedCurrent())
            {
                ResetPreview();
                return DesktopModuleRecoveryStatus.Stale;
            }
            var restored = await service.RestoreAsync(_config, entry.Plan,
                () => entry.Route == SelectedRoute, () => ReadCapability(entry.Route), token);
            ResetPreview();
            if (restored.RestoredVersion is { } committed)
                _undo = (committed, entry.Plan.Previous);
            return restored.Status;
        });

        void RenderPreview(DesktopModuleRecoveryPreview plan, DesktopModuleCapability capability)
        {
            (DesktopConnectionModule Module, string Fa, string En)[] labels =
            [
                (DesktopConnectionModule.Advertising, "دامنه‌های تبلیغاتی", "Advertising domains"),
                (DesktopConnectionModule.Tracking, "ردیاب‌های منتخب", "Selected trackers"),
                (DesktopConnectionModule.Udp443, "مسدودسازی UDP روی پورت ۴۴۳", "Block UDP 443"),
                (DesktopConnectionModule.RouteCheck, "بررسی خودکار مسیر", "Automatic route check"),
            ];
            static string OnOff(bool value) => value ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off");
            foreach (var (module, fa, en) in labels)
            {
                var before = plan.Previous.Get(module);
                var after = plan.Checkpoint.Get(module);
                if (before == after) continue;
                var text = $"{FoxUi.T(fa, en)}: {OnOff(before)} → {OnOff(after)}";
                if (after && capability.Evaluate(module) is var allowed && allowed != DesktopModuleCompatibility.Supported)
                    text += " · " + CapabilityReason(allowed);
                rows.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
                if (after && module == DesktopConnectionModule.RouteCheck)
                    rows.Children.Add(Text("با روشن کردن این گزینه، بعد از اتصال یک درخواست اندازه‌گیری به مقصد تست تأخیرِ تنظیم‌شده فرستاده می‌شود.",
                        "Enabling this sends one delay request to the configured test destination after connecting."));
            }
        }
        return card;
    }
}

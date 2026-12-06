using Avalonia.Automation;
using Avalonia.Layout;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildManagedFilterExceptionsCard()
    {
        var open = new Button { Name = "modulesFilterExceptions", HorizontalAlignment = HorizontalAlignment.Stretch };
        void UpdateCaption()
        {
            open.Content = FoxUi.T("مدیریت استثناهای مسدودسازی", "Manage filter exceptions");
            AutomationProperties.SetName(open, (string)open.Content);
        }
        UpdateCaption();
        IDisposable? watch = null;
        open.AttachedToVisualTree += (_, _) => watch ??= DesktopLiveLanguage.WatchCaptions(open, UpdateCaption);
        open.DetachedFromVisualTree += (_, _) => { watch?.Dispose(); watch = null; };
        open.Click += async (_, _) =>
        {
            if (_syncing || !open.IsEnabled || TopLevel.GetTopLevel(open) is not Window owner) return;
            open.IsEnabled = false;
            try
            {
                var route = SelectedRoute;
                var baseline = _config.GuiItem.ReadModulePreferences();
                var capability = await ReadCapability(route);
                if (SelectedRoute != route || !ReferenceEquals(baseline, _config.GuiItem.ReadModulePreferences()) ||
                    !ReferenceEquals(TopLevel.GetTopLevel(open), owner)) return;

                bool SameSelection() => SelectedRoute == route;
                async Task<bool> IsStillQualified()
                {
                    if (!SameSelection()) return false;
                    try
                    {
                        return await ReadCapability(route).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false) == capability &&
                            SameSelection();
                    }
                    catch (TimeoutException) { return false; }
                }

                var ads = capability.Evaluate(DesktopConnectionModule.Advertising);
                var trackers = capability.Evaluate(DesktopConnectionModule.Tracking);
                var window = new ManagedFilterExceptionsWindow(baseline.ManagedFilterExceptions,
                    ads == DesktopModuleCompatibility.Supported ? null : CapabilityReason(ads),
                    trackers == DesktopModuleCompatibility.Supported ? null : CapabilityReason(trackers),
                    (mask, token) => ConfigHandler.CommitManagedFilterExceptions(_config, baseline, mask,
                        capability, SameSelection, IsStillQualified, token));
                await window.ShowDialog(owner);
                UpdateStatus();
            }
            finally { open.IsEnabled = true; }
        };
        return Card("⊘", "استثناهای تبلیغات و ردیاب‌ها", "Ad and tracker exceptions",
            "دامنه و زیردامنه‌های آن را فقط از فهرست داخلی این دو ماژول کنار بگذارید.",
            "Exclude a domain family and its subdomains from these two built-in module lists only.", open);
    }
}

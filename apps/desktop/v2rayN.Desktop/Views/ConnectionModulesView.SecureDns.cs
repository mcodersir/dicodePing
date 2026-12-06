using Avalonia.Markup.Xaml.MarkupExtensions;
using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private readonly TextBlock _secureDnsSummary = new()
    {
        Name = "modulesSecureDnsSummary", TextWrapping = TextWrapping.Wrap,
    };

    private Border BuildSecureDnsCard()
    {
        var open = new Button
        {
            Name = "modulesOpenSecureDns",
            IsEnabled = _modules.CanOpenSecureDns,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var card = Card("◇", "DNS رمزگذاری‌شده", "Encrypted DNS",
            "تنظیمات فعلی DNS را باز می‌کند. گزارش فقط نوع ثبت‌شده در پیکربندی تولیدشده را نشان می‌دهد، نه استفادهٔ واقعی یا جلوگیری از نشت.",
            "Opens the existing DNS settings. The report lists formats in generated configuration, not actual usage or leak protection.", open);
        const string caption = "DicodeLoc.menuDNSSetting";
        open.Bind(Button.ContentProperty, new DynamicResourceExtension(caption));
        open.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new DynamicResourceExtension(caption));
        ((StackPanel)card.Child!).Children.Add(_secureDnsSummary);
        open.Click += (_, _) =>
        {
            if (open.IsEnabled) SecureDnsEditorRequested?.Invoke();
        };
        return card;
    }

    private void UpdateSecureDnsSummary()
    {
        if (_modules.ReadSecureDnsSummary() is not { } receipt)
        {
            _secureDnsSummary.Text = FoxUi.T("گزارش پیکربندی DNS برای اتصال فعلی تأیید نشده است.",
                "No qualified DNS configuration report for the current connection.");
            return;
        }
        var formats = new List<string>(4);
        if (receipt.Formats.HasFlag(DesktopEncryptedDnsFormats.Https)) formats.Add("DoH");
        if (receipt.Formats.HasFlag(DesktopEncryptedDnsFormats.Tls)) formats.Add("DoT");
        if (receipt.Formats.HasFlag(DesktopEncryptedDnsFormats.Quic)) formats.Add("DoQ");
        if (receipt.Formats.HasFlag(DesktopEncryptedDnsFormats.Http3)) formats.Add("DoH/HTTP/3");
        var listed = string.Join(FoxUi.T("، ", ", "), formats);
        _secureDnsSummary.Text = formats.Count > 0
            ? FoxUi.T($"نوع رمزگذاری‌شده در پیکربندی: {listed}.", $"Encrypted formats in configuration: {listed}.")
            : FoxUi.T("نوع رمزگذاری‌شده‌ای در محدودهٔ این بررسی دیده نشد.",
                "No encrypted format covered by this check was observed.");
        if (receipt.OtherUpstreamEntries)
            _secureDnsSummary.Text += FoxUi.T(
                " ورودی‌های دیگری هم وجود دارند که ممکن است رمزگذاری‌نشده یا خارج از محدودهٔ بررسی باشند.",
                " Other upstream entries may be unencrypted or outside this check's scope.");
    }
}

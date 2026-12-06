using Avalonia.Markup.Xaml.MarkupExtensions;
using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private readonly TextBlock _manualRoutingSummary = new()
    {
        Name = "modulesManualRoutingSummary", TextWrapping = TextWrapping.Wrap,
    };

    private Border BuildManualRoutingCard()
    {
        var open = new Button
        {
            Name = "modulesOpenManualRouting",
            IsEnabled = _modules.CanOpenManualRouting,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var card = Card("⇥", "قوانین مسیریابی دستی", "Manual routing rules",
            "ویرایشگر تنظیمات مسیریابی را باز می‌کند. باز کردن آن اتصال را تغییر نمی‌دهد. نتیجهٔ تولید قانون با اجرای آن فرق دارد.",
            "Opens the routing settings editor without changing the connection. Generation is separate from rule execution.", open);
        const string caption = "DicodeLoc.menuRoutingSetting";
        open.Bind(Button.ContentProperty, new DynamicResourceExtension(caption));
        open.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new DynamicResourceExtension(caption));
        ((StackPanel)card.Child!).Children.Add(_manualRoutingSummary);
        if (_modules.CanInspectSavedIranRouting)
            ((StackPanel)card.Child!).Children.Add(BuildIranRoutingGuidance());
        open.Click += (_, _) =>
        {
            if (open.IsEnabled) ManualRoutingEditorRequested?.Invoke();
        };
        return card;
    }

    private void UpdateManualRoutingSummary()
    {
        _manualRoutingSummary.Text = _modules.ReadManualRoutingSummary() is { } receipt
            ? FoxUi.T(
                $"پیکربندی تولیدشده برای فرایند فعلی: از {receipt.ConsideredRows} ردیف بررسی‌شده، {receipt.IncludedRows} ردیف در {receipt.OutputRules} قانون خروجی آمده و {receipt.OmittedRows} ردیف نیامده است. این تعداد اجرای قوانین را تأیید نمی‌کند.",
                $"Configuration generated for this process: {receipt.IncludedRows} of {receipt.ConsideredRows} reviewed rows contributed {receipt.OutputRules} output rules; {receipt.OmittedRows} were omitted. This does not confirm rule execution.")
            : FoxUi.T(
                "برای اتصال فعلی گزارشی از تولید قانون تأیید نشده است. پیکربندی واردشده یا مسیر خارج از دامنهٔ بررسی تغییر نمی‌کند.",
                "No qualified rule-generation report for the current connection. Imported and out-of-scope configurations are not changed.");
    }
}

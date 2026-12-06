using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildConfigStructureCard()
    {
        const string caption = "DicodeLoc.DicodeOpenConfigStructureCheck";
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
        label.Bind(TextBlock.TextProperty, new DynamicResourceExtension(caption));
        var button = new Button
        {
            Name = "modulesConfigStructure",
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var card = Card("{}", "بررسی ساختار کانفیگ JSON", "JSON configuration structure check",
            "متن را خودتان وارد کنید. فقط ساختار JSON بررسی می‌شود؛ کانفیگ اجرا، ذخیره یا وارد نمی‌شود.",
            "Paste the text yourself. Only its JSON structure is checked; the configuration is not run, saved, or imported.", button);
        button.Bind(AutomationProperties.NameProperty, new DynamicResourceExtension(caption));
        button.Click += async (_, _) =>
        {
            if (!button.IsEnabled || TopLevel.GetTopLevel(button) is not Window owner) return;
            button.IsEnabled = false;
            try { await new ConfigStructureCheckWindow().ShowDialog(owner); }
            finally { button.IsEnabled = true; }
        };
        return card;
    }
}

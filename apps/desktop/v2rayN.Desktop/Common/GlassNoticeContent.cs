using Avalonia.Controls.Notifications;
using Avalonia.Layout;
using v2rayN.Desktop.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace v2rayN.Desktop.Common;

internal static class GlassNoticeContent
{
    internal static Control Create(string content, NotificationType type, double maxWidth, FlowDirection flow)
    {
        var (label, glyph, key) = type switch
        {
            NotificationType.Error => (FoxUi.T("کار انجام نشد", "Action failed"), "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M9,9 L15,15 M15,9 L9,15", "DicodeNoticeError"),
            NotificationType.Warning => (FoxUi.T("نیاز به توجه", "Needs attention"), "M12,3 L22,20 H2 Z M12,9 V13 M12,16 V16.2", "DicodeNoticeWarning"),
            NotificationType.Success => (FoxUi.T("انجام شد", "Done"), "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M8,12 L11,15 L16,9", "DicodeConnectedStatus"),
            _ => (FoxUi.T("اطلاع‌رسانی", "Information"), "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M12,8 V8.2 M12,11 V16", "DicodeNoticeInfo"),
        };
        var icon = new Path
        {
            Data = Geometry.Parse(glyph), Width = 19, Height = 19, Stretch = Stretch.Uniform,
            StrokeThickness = 1.65, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0),
        };
        icon.Bind(Path.StrokeProperty, icon.GetResourceObservable(key));
        var heading = new TextBlock { Text = label, FontWeight = FontWeight.SemiBold };
        heading.Bind(TextBlock.ForegroundProperty, heading.GetResourceObservable(key));
        var details = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        details.Bind(TextBlock.ForegroundProperty, details.GetResourceObservable("DicodeTextPrimary"));
        var text = new StackPanel { Spacing = 2, Children = { heading, details } };
        Grid.SetColumn(text, 1);
        return new Grid
        {
            MaxWidth = maxWidth, FlowDirection = flow,
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10,
            Children = { icon, text },
        };
    }
}

using Avalonia.Automation;
using Avalonia.Layout;

namespace v2rayN.Desktop.Views;

/// <summary>A static visual cue for work without a known completion percentage.
/// Keep the operation's real status in adjacent text; never present this as a progress bar.
/// </summary>
public sealed class StaticBusyCue : Border
{
    private static readonly Geometry Dots = Geometry.Parse(
        "M2,0 A2,2 0 1,0 2,4 A2,2 0 1,0 2,0 Z M9,0 A2,2 0 1,0 9,4 A2,2 0 1,0 9,0 Z M16,0 A2,2 0 1,0 16,4 A2,2 0 1,0 16,0 Z");

    public StaticBusyCue()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        MaxWidth = 28;
        MinHeight = 16;
        Padding = new Thickness(5, 4);
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        var glyph = new Avalonia.Controls.Shapes.Path
        {
            Data = Dots,
            Width = 18, Height = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Uniform,
        };
        glyph.Bind(Avalonia.Controls.Shapes.Path.FillProperty, glyph.GetResourceObservable("DicodeTextSecondary"));
        this.Bind(BackgroundProperty, this.GetResourceObservable("DicodeSelection"));
        Child = glyph;
    }
}

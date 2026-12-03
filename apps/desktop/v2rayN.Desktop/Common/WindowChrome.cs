using Avalonia.Automation;
using Avalonia.Controls.Chrome;
using Path = Avalonia.Controls.Shapes.Path;
using v2rayN.Desktop.Views;
using Avalonia.Layout;

namespace v2rayN.Desktop.Common;

internal static class WindowChrome
{
    internal static void ApplyGlassBackdrop(Window window)
    {
        var appearance = window.GetResourceObservable("DicodeGlassEnabled").Subscribe(enabled =>
        {
            window.Classes.Set("DicodeGlassControls", enabled is true);
            if (!OperatingSystem.IsWindows())
                return;
            window.TransparencyLevelHint = enabled is true
                ? [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None]
                : [WindowTransparencyLevel.None];
        });
        var transparency = window.GetObservable(TopLevel.ActualTransparencyLevelProperty).Subscribe(level =>
        {
            window.Classes.Set("DicodeBackdropBlurred",
                level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur);
        });
        window.Closed += (_, _) =>
        {
            appearance.Dispose();
            transparency.Dispose();
        };
    }

    internal static void Attach(Window window)
    {
        if (window.WindowDecorations != WindowDecorations.Full || window.Content is not Control content)
            return;

        window.Content = null;
        // Extend the real client surface to the edge instead of stacking our caption
        // below a second native border. The native hit test still owns dragging.
        window.WindowDecorations = WindowDecorations.None;
        window.ExtendClientAreaTitleBarHeightHint = 0;
        window.ExtendClientAreaToDecorationsHint = true;

        var title = new TextBlock
        {
            Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12,
        };
        title.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        var titleArea = new Border { Background = Brushes.Transparent, Child = title };
        WindowDecorationProperties.SetElementRole(titleArea, WindowDecorationsElementRole.TitleBar);

        // A single horizontal Path has zero geometric height and can disappear
        // under uniform stretching. A filled bar keeps a real, visible size.
        var minimizeGlyph = new Avalonia.Controls.Shapes.Rectangle
        {
            Name = "DicodeCaptionMinimizeGlyph", Width = 11, Height = 1.5,
            RadiusX = 0.75, RadiusY = 0.75,
        };
        var minimize = CaptionButton(minimizeGlyph, "DicodeCaptionMinimize", FoxUi.T("کوچک‌کردن", "Minimize"),
            () => window.WindowState = WindowState.Minimized);
        minimizeGlyph.Bind(Avalonia.Controls.Shapes.Rectangle.FillProperty, minimize.GetObservable(Button.ForegroundProperty));
        var maximize = CaptionButton(CaptionPath("M2,2 H10 V10 H2 Z"), "DicodeCaptionMaximize", FoxUi.T("بزرگ‌کردن یا بازگرداندن", "Maximize or restore"),
            () => ToggleMaximize(window));
        ((Path)maximize.Content!).Bind(Path.DataProperty, window.GetObservable(Window.WindowStateProperty)
            .Select(state => Geometry.Parse(state == WindowState.Maximized
                ? "M4,2 H10 V8 M2,4 H8 V10 H2 Z" : "M2,2 H10 V10 H2 Z")));

        var close = CaptionButton(CaptionPath("M2,2 L10,10 M10,2 L2,10"), "DicodeCaptionClose", FoxUi.T("بستن", "Close"), window.Close);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { minimize, maximize, close } };
        Grid.SetColumn(buttons, 1);
        var caption = new Grid { FlowDirection = FlowDirection.LeftToRight, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { titleArea, buttons } };
        var surface = new Border { Name = "DicodeWindowCaption", Child = caption };
        surface.Classes.Add("DicodeCaption");
        DockPanel.SetDock(surface, Dock.Top);
        var layout = new DockPanel { Children = { surface, content } };
        var tint = new Border { Classes = { "DicodeWindowTint" } };
        var wrapper = new Grid { Children = { tint, layout } };

        var hasTaskbarEntry = window.GetObservable(Window.ShowInTaskbarProperty);
        minimize.Bind(Button.IsVisibleProperty,
            window.GetObservable(Window.CanMinimizeProperty).CombineLatest(hasTaskbarEntry, (can, shown) => can && shown));
        maximize.Bind(Button.IsVisibleProperty, window.GetObservable(Window.CanResizeProperty).CombineLatest(
            window.GetObservable(Window.CanMaximizeProperty), hasTaskbarEntry, (resize, can, shown) => resize && can && shown));
        window.Content = wrapper;
    }

    private static void ToggleMaximize(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private static Path CaptionPath(string geometry) => new()
    {
        Width = 12, Height = 12, Stretch = Stretch.Uniform,
        StrokeThickness = 1.15, Data = Geometry.Parse(geometry),
    };

    private static Button CaptionButton(Control icon, string id, string name, Action clicked)
    {
        var button = new Button
        {
            Name = id, Content = icon, Width = 44, Height = 32, MinHeight = 32, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("DicodeCaptionButton");
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        if (icon is Path path)
            path.Bind(Path.StrokeProperty, button.GetObservable(Button.ForegroundProperty));
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => clicked();
        return button;
    }
}
